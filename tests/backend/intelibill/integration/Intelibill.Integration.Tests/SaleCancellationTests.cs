using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Intelibill.Application.Common.Time;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Intelibill.Infrastructure.Options;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class SaleCancellationTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private static readonly JsonSerializerOptions TillSourceJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ApiWebApplicationFactory factory = new(fixture, services =>
    {
        services.RemoveAll<IBusinessClock>();
        services.AddSingleton<SettableClock>();
        services.AddSingleton<IBusinessClock>(
            sp => new Intelibill.Infrastructure.Services.Time.BusinessClock(sp.GetRequiredService<SettableClock>()));
    },
        // The one test whose request is meant to give up on a held lock waits production's budget, not the raised one.
        productionLockBudgets: RunningTest.Is(nameof(BatchLockTimeout_IsRetryableAndRollsBackAllEffects)));
    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    public ValueTask InitializeAsync() => factory.InitializeAsync();
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public void Dispose() { factory.Dispose(); GC.SuppressFinalize(this); }

    private sealed record Seed(HttpClient Client, Guid ShopId, Guid ActorId, Sale Sale, Guid BatchId, Guid CustomerId);
    private async Task<Seed> SeedAsync(
        decimal paid = 200m,
        PaymentMethod method = PaymentMethod.Cash,
        bool split = false,
        decimal cost = 60m,
        decimal quantity = 2m,
        bool enablePosting = true)
    {
        var (client, actor, shop) = await EnrollCancellationOwnerAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var customer = Customer.Create(shop, "Buyer", Guid.NewGuid().ToString("N")[..10], null);
        var item = Item.Create(shop, "Sugar", null, "kg", Guid.NewGuid().ToString("N"), true, actor);
        var batch = InventoryBatch.Create(shop, item.Id, "LOT", 8m, cost, 100m, 100m, 0m, false, null, null, null, actor).Value;
        var stock = Inventory.Create(shop, item.Id, 8m, 0m, 100m, actor).Value;
        var now = factory.Services.GetRequiredService<IBusinessClock>().UtcNow;
        var total = quantity * 100m;
        SaleLineInput Line(
            decimal q) => new(
                shop,
                SaleLineType.Goods,
                item.Id,
                batch.Id,
                null,
                "Frozen sugar",
                "SUGAR",
                q,
                cost,
                100m,
                100m,
                0m,
                false,
                false);
        var sale = Sale.Record(
            shop,
            actor,
            Guid.NewGuid().ToString("N"),
            "HASH",
            "A/2627/000001",
            split ? [Line(1m), Line(1m)] : [Line(quantity)],
            customer.Id,
            "Buyer",
            null,
            method,
            paid,
            total - paid,
            now,
            BusinessDay.InDefaultZone(now)).Value;
        AttachFrozenReceipt(sale, now, total);
        db.AddRange(customer, item, batch, stock, sale);
        if (paid < total)
        {
            db.Add(
                CustomerLedgerEntry.Create(
                    shop,
                    customer.Id,
                    sale.Id,
                    CustomerLedgerEntryType.SaleDue,
                    total - paid,
                    sale.BusinessDate,
                    null,
                    actor).Value);
        }

        await db.SaveChangesAsync();
        if (enablePosting)
        {
            var rollout = factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
            rollout.Enabled = true;
            rollout.AllowedShopIds = [shop];
        }
        return new(client, shop, actor, sale, batch.Id, customer.Id);
    }

    internal static void AttachFrozenReceipt(Sale sale, DateTimeOffset now, decimal total)
    {
        sale.AttachInvoiceDocument(
            new(2, InvoiceDocumentType.Receipt, now, sale.BusinessDate, 2026, "A", sale.InvoiceNumber,
            new(
                "Frozen seller",
                "Shop",
                "Address",
                "29",
                "Karnataka",
                null,
                TaxRegime.Unregistered), new("Frozen buyer", null, null, null, null, null), "29", "Karnataka", false, false,
            sale.Items.Select(
                (
                    x,
                    i) => new InvoiceDocumentLine(
                        i + 1,
                        "Frozen sugar",
                        null,
                        "KGS",
                        x.Quantity,
                        100m,
                        0m,
                        x.TotalAmount,
                        0m,
                        true,
                        [],
                        x.TotalAmount)).ToArray(),
            new(
                0m,
                total,
                [],
                0m,
                0m,
                total), [InvoiceDeclaration.NotRegisteredUnderGst], InvoiceSignatureMode.AuthorisedSignatory, "component-split/1"),
            GstReturnMonth.Of(sale.BusinessDate));
    }

    private async Task<(HttpClient client, Guid actor, Guid shop)> EnrollCancellationOwnerAsync()
    {
        var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        var registration = await client.EnrollAsync(
            new
            {
                email = $"cancel-{Guid.NewGuid():N}@test.com",
                password = "Pass123!Aa",
                firstName = "Cancel",
                lastName = "Owner",
                phoneNumber = $"+91{Random.Shared.NextInt64(1000000000, 9999999999)}"
            });
        registration.EnsureSuccessStatusCode();
        var token = (await registration.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var create = await client.PostAsJsonAsync(
            "/api/shops",
            new { name = "Cancellation shop", address = "Address", city = "City", state = "Karnataka", pincode = "560001" });
        create.EnsureSuccessStatusCode();
        token = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var actor = Guid.Parse(jwt.Subject);
        var shop = Guid.Parse(jwt.Claims.Single(x => x.Type == "active_shop_id").Value);
        return (client, actor, shop);
    }
    private static object Request(
        Seed s,
        string key = "cancel-key",
        uint? version = null,
        bool goods = true,
        bool? cash = null,
        string reason = "Mistaken entry") => new
        {
            operationKey = key,
            expectedVersion = version ?? s.Sale.Version,
            reason,
            goodsRecoveredConfirmed = goods,
            cashRefundConfirmed = cash ?? s.Sale.PaidAmount > 0m
        };

    [Theory]
    [InlineData(200, false)]
    [InlineData(0, false)]
    [InlineData(80, false)]
    [InlineData(200, true)]
    public async Task ExactStockAndSettlement_RetainsIssuedReceipt(decimal paid, bool split)
    {
        var s = await SeedAsync(paid, split: split);
        var preview = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var p = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(p.GetProperty("eligible").GetBoolean());
        Assert.Equal(200m - paid, p.GetProperty("dueReductionAmount").GetDecimal());
        Assert.Equal(paid, p.GetProperty("cashRefundAmount").GetDecimal());
        var response = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(x => x.Id == s.BatchId)).Quantity);
        Assert.Equal(10m, (await db.Inventory.SingleAsync(x => x.ShopId == s.ShopId)).Quantity);
        var persisted = await db.Sales.SingleAsync(x => x.Id == s.Sale.Id);
        Assert.Equal(SaleStatus.Cancelled, persisted.Status);
        Assert.Equal(200m, persisted.TotalAmount);
        Assert.Equal("Frozen seller", persisted.InvoiceDocument!.Seller.LegalName);
        Assert.Equal(200m, (await db.Set<SaleCancellation>().SingleAsync()).TotalAmount);
        Assert.Equal(
            0m,
            await scope.ServiceProvider.GetRequiredService<ICustomerLedgerEntryRepository>().GetCustomerBalanceAsync(
                s.ShopId,
                s.CustomerId));
        Assert.Equal(
            2m,
            await db.StockTransactions.Where(
                x => x.ShopId == s.ShopId && x.TransactionType == StockTransactionType.SaleCancellation).SumAsync(x => x.Quantity));
    }

    [Fact]
    public async Task RefundConfirmationCannotTurnCardIntoCash()
    {
        var s = await SeedAsync(method: PaymentMethod.Card);
        var p = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, p.StatusCode);
        var preview = await p.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(200m, preview.GetProperty("externalRefundAmount").GetDecimal());
        Assert.False(preview.GetProperty("eligible").GetBoolean());
        var result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Set<SaleCancellation>().ToListAsync());
        Assert.Empty(await db.OperationReceipts.ToListAsync());
        Assert.Equal(8m, (await db.InventoryBatches.SingleAsync()).Quantity);
    }
    private async Task AssertUntouchedAsync(Seed s, decimal expectedQuantity = 8m)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Set<SaleCancellation>().Where(x => x.ShopId == s.ShopId).ToListAsync());
        Assert.Empty(await db.OperationReceipts.Where(x => x.ShopId == s.ShopId).ToListAsync());
        Assert.Empty(await db.StockTransactions.Where(x => x.ShopId == s.ShopId).ToListAsync());
        Assert.Empty(
            await db.CustomerLedgerEntries.Where(
                x => x.ShopId == s.ShopId && x.EntryType == CustomerLedgerEntryType.SaleCancellationCredit).ToListAsync());
        Assert.Equal(8m, (await db.Inventory.SingleAsync(x => x.ShopId == s.ShopId)).Quantity);
        Assert.Equal(expectedQuantity, (await db.InventoryBatches.SingleAsync(x => x.Id == s.BatchId)).Quantity);
        Assert.Equal(SaleStatus.Posted, (await db.Sales.SingleAsync(x => x.Id == s.Sale.Id)).Status);
    }
}
