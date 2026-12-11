using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class AuditSlice2aIntegrationTests(PostgreSqlTestFixture fixture)
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task BankDetailsUpdate_CapturesDiffMasksAccountNumberAndSkipsNoOpUpdate()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-bank");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var createPayload = new
        {
            bankName = "HDFC Bank",
            accountNumber = "123456789012",
            accountType = "Current",
            ifscCode = "HDFC0000123",
            accountHolderName = "Shop Owner",
        };
        using var createResponse = await client.PutAsJsonAsync($"/api/shops/{shopId}/bank-details", createPayload);
        createResponse.EnsureSuccessStatusCode();

        var updatePayload = new
        {
            bankName = "ICICI Bank",
            accountNumber = "987654321098",
            accountType = "Current",
            ifscCode = "ICIC0000456",
            accountHolderName = "Shop Owner",
        };
        using var updateResponse = await client.PutAsJsonAsync($"/api/shops/{shopId}/bank-details", updatePayload);
        updateResponse.EnsureSuccessStatusCode();

        // Identical update must produce zero additional audit events.
        using var noOpResponse = await client.PutAsJsonAsync($"/api/shops/{shopId}/bank-details", updatePayload);
        noOpResponse.EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        var bankRows = (await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopId)
            .OrderBy(e => e.Id)
            .ToListAsync())
            .Where(e => e.Payload.Contains("BankAccount.", StringComparison.Ordinal))
            .ToList();
        await uow.CommitTransactionAsync();

        Assert.Equal(2, bankRows.Count);
        Assert.Contains(AuditActions.BankAccountCreated, bankRows[0].Payload, StringComparison.Ordinal);
        Assert.Contains(AuditActions.BankAccountUpdated, bankRows[1].Payload, StringComparison.Ordinal);
        Assert.All(bankRows, row => Assert.DoesNotContain("123456789012", row.Payload, StringComparison.Ordinal));
        Assert.All(bankRows, row => Assert.DoesNotContain("987654321098", row.Payload, StringComparison.Ordinal));
        Assert.All(bankRows, row => Assert.DoesNotContain("Shop Owner", row.Payload, StringComparison.Ordinal));

        using var updateDoc = JsonDocument.Parse(bankRows[1].Payload);
        var changes = updateDoc.RootElement.GetProperty("changes").EnumerateArray().ToList();
        var acctChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "AccountNumber");
        Assert.True(acctChange.GetProperty("changed").GetBoolean());
        var bankChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "BankName");
        Assert.Equal("HDFC Bank", bankChange.GetProperty("from").GetString());
        Assert.Equal("ICICI Bank", bankChange.GetProperty("to").GetString());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SavepointRollbackAndFailedSave_ProduceOnlyCommittedEventsWithNoStaleLeak()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, _) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-sp");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var recorder = scope.ServiceProvider.GetRequiredService<IAuditRecorder>();

        var actorId = await db.ShopMemberships
            .AsNoTracking()
            .Where(m => m.ShopId == shopId)
            .Select(m => m.UserId)
            .FirstAsync();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        await uow.CreateSavepointAsync("before_item");

        var rolledBackItem = Item.Create(shopId, "Rolled Back", null, "pcs", "RB-001", true, actorId);
        db.Items.Add(rolledBackItem);
        recorder.Stage(new StagedAuditEvent(
            shopId,
            AuditActions.ExpiryPolicyRevised,
            AuditCategory.Settings,
            new AuditEntityRef("ExpiryPolicy", "rolled-back-ep")));
        await uow.SaveChangesAsync();

        await uow.RollbackToSavepointAsync("before_item");
        uow.ClearChanges();

        var committedItem = Item.Create(shopId, "Committed Rice", null, "kg", "CM-001", true, actorId);
        db.Items.Add(committedItem);
        await uow.SaveChangesAsync();
        await uow.CommitTransactionAsync();

        // Trigger a real unique-constraint violation on duplicate barcode while staging an event, then save an unrelated till.
        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        db.Items.Add(Item.Create(shopId, "Dup Barcode", null, "kg", "CM-001", true, actorId));
        recorder.Stage(new StagedAuditEvent(
            shopId,
            AuditActions.ExpiryPolicyRevised,
            AuditCategory.Settings,
            new AuditEntityRef("ExpiryPolicy", "failed-save-ep")));
        await Assert.ThrowsAsync<DbUpdateException>(() => uow.SaveChangesAsync());
        await uow.RollbackTransactionAsync();
        uow.ClearChanges();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        db.Tills.Add(Till.Create(shopId, "Front Desk", actorId, DateTimeOffset.UtcNow).Value);
        await uow.SaveChangesAsync();
        await uow.CommitTransactionAsync();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        var rows = await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopId)
            .OrderBy(e => e.Id)
            .ToListAsync();
        await uow.CommitTransactionAsync();

        Assert.Contains(rows, r => r.Payload.Contains("CM-001", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.TillCreated, StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Payload.Contains("RB-001", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Payload.Contains("rolled-back-ep", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Payload.Contains("failed-save-ep", StringComparison.Ordinal));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task EntityOwnedShopIdAndPurchaseBasisSwitch_CommitCleanlyUnderForcedRls()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopA, _) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-shop-a");
        var (shopB, _) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-shop-b");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var actorScope = scope.ServiceProvider.GetRequiredService<IAuditActorScope>();

        using (actorScope.UseWorker("AuditSlice2aIntegrationTest"))
        {
            await uow.BeginTransactionAsync();
            await tenantScope.EnterAsync(shopB, CancellationToken.None);

            var shopEntity = await db.Shops.SingleAsync(s => s.Id == shopB);
            var switched = shopEntity.SwitchToSupplierBills(new DateOnly(2026, 12, 8));
            Assert.False(switched.IsError);
            await uow.SaveChangesAsync();
            await uow.CommitTransactionAsync();
        }

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopB, CancellationToken.None);
        var shopBRows = await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopB)
            .OrderBy(e => e.Id)
            .ToListAsync();
        await uow.CommitTransactionAsync();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopA, CancellationToken.None);
        var shopARows = (await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopA)
            .ToListAsync())
            .Where(e => e.Payload.Contains(AuditActions.PurchaseBasisChanged, StringComparison.Ordinal))
            .ToList();
        await uow.CommitTransactionAsync();

        Assert.Empty(shopARows);
        var basisRow = Assert.Single(shopBRows, r => r.Payload.Contains(AuditActions.PurchaseBasisChanged, StringComparison.Ordinal));
        Assert.DoesNotContain(shopBRows, r => r.Payload.Contains(AuditActions.ShopUpdated, StringComparison.Ordinal));
        using var doc = JsonDocument.Parse(basisRow.Payload);
        Assert.Equal(shopB.ToString("D"), doc.RootElement.GetProperty("shopId").GetString());
        Assert.Equal("System", doc.RootElement.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal("AuditSlice2aIntegrationTest", doc.RootElement.GetProperty("actor").GetProperty("role").GetString());
    }
}
