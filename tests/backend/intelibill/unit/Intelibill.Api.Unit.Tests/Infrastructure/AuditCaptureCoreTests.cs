using System.Security.Claims;
using System.Text.Json;
using Intelibill.Api.Services.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class AuditCaptureCoreTests
#pragma warning restore CA1506
{
    private static readonly Guid ShopA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ShopB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid UserId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public async Task Save_ScansOnceAndPersistsTrackedEditsAndAuditFieldsTogether()
    {
        await using var context = CreateHarness().Context;
        var first = Item.Create(ShopA, "Rice", "Aged", "kg", "BAR-001", true, UserId, "1006", 5m);
        var second = Item.Create(ShopA, "Grain", "Aged", "kg", "BAR-002", true, UserId, "1006", 5m);
        context.Items.AddRange(first, second);
        await context.SaveChangesAsync();

        first.Update("Premium rice", "Aged", "BAR-001", true, UserId, "1006", 5m, false);
        second.Update("Premium grain", "Aged", "BAR-002", true, UserId, "1006", 5m, false);
        var scans = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => scans++;
        await context.SaveChangesAsync();

        Assert.Equal(1, scans);
        Assert.True(context.ChangeTracker.AutoDetectChangesEnabled);
        var saved = await context.Items.AsNoTracking().OrderBy(item => item.Name).ToListAsync();
        Assert.Equal(["Premium grain", "Premium rice"], saved.Select(item => item.Name));
        Assert.NotNull(saved[0].UpdatedAt);
        Assert.Equal(saved[0].UpdatedAt, saved[1].UpdatedAt);
        var events = await context.AuditOutboxEntries.AsNoTracking().ToListAsync();
        Assert.Equal(2, events.Count(row => row.Payload.Contains(AuditActions.ItemUpdated, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSave_RestoresCallersChangeDetectionSetting(bool enabled)
    {
        await using var context = CreateHarness(extraInterceptor: new FailOnceInterceptor()).Context;
        context.ChangeTracker.AutoDetectChangesEnabled = enabled;

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(enabled, context.ChangeTracker.AutoDetectChangesEnabled);
        await context.SaveChangesAsync();
        Assert.Equal(enabled, context.ChangeTracker.AutoDetectChangesEnabled);
    }

    [Fact]
    public async Task GenericChangeCapture_RecordsOriginalVsCurrentDiffsAndSkipsNoOpUpdate()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var item = Item.Create(ShopA, "Basmati Rice", "Aged", "kg", "BAR-001", true, UserId, "1006", 5m);
        context.Items.Add(item);
        await context.SaveChangesAsync();

        // No-op DbSet.Update marks every property modified, but must produce zero audit events.
        context.Items.Update(item);
        await context.SaveChangesAsync();

        var afterNoOp = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        var createdRow = Assert.Single(afterNoOp);
        Assert.Contains(AuditActions.ItemCreated, createdRow.Payload, StringComparison.Ordinal);

        // Real modification records exact original-versus-current diffs for commercial fields.
        item.Update("Premium Basmati", "Aged", "BAR-001", true, UserId, "100630", 12m, false);
        context.Items.Update(item);
        await context.SaveChangesAsync();

        var afterUpdate = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, afterUpdate.Count);

        using var doc = JsonDocument.Parse(afterUpdate[1].Payload);
        Assert.Equal(AuditActions.ItemUpdated, doc.RootElement.GetProperty("action").GetString());
        var changes = doc.RootElement.GetProperty("changes").EnumerateArray().ToList();
        var nameChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "ItemName");
        Assert.Equal("Basmati Rice", nameChange.GetProperty("from").GetString());
        Assert.Equal("Premium Basmati", nameChange.GetProperty("to").GetString());
        var taxChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "DefaultTaxRatePercent");
        Assert.Equal("5", taxChange.GetProperty("from").GetString());
        Assert.Equal("12", taxChange.GetProperty("to").GetString());
        Assert.DoesNotContain(changes, c => c.GetProperty("field").GetString() == "Uom");

        // Deactivating emits Item.Deactivated.
        item.Update("Premium Basmati", "Aged", "BAR-001", false, UserId, "100630", 12m, false);
        await context.SaveChangesAsync();

        var afterDeactivate = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(3, afterDeactivate.Count);
        using var deactivatedDoc = JsonDocument.Parse(afterDeactivate[2].Payload);
        Assert.Equal(AuditActions.ItemDeactivated, deactivatedDoc.RootElement.GetProperty("action").GetString());
    }

    [Fact]
    public async Task GenericChangeCapture_MasksPersonalFieldsAndRecordsBankAccountDeleteAsDeactivated()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var account = BankAccount.Create(ShopA, "HDFC", "1234567890", BankAccountType.Current, "HDFC0000123", "Ravi Kumar");
        context.BankAccounts.Add(account);
        await context.SaveChangesAsync();

        account.Update("ICICI", "9999888877", BankAccountType.Current, "ICIC0000456", "Ravi Kumar");
        await context.SaveChangesAsync();

        context.BankAccounts.Remove(account);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.DoesNotContain("1234567890", row.Payload, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.DoesNotContain("9999888877", row.Payload, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.DoesNotContain("Ravi Kumar", row.Payload, StringComparison.Ordinal));

        using var updateDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal(AuditActions.BankAccountUpdated, updateDoc.RootElement.GetProperty("action").GetString());
        var changes = updateDoc.RootElement.GetProperty("changes").EnumerateArray().ToList();
        var acctChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "AccountNumber");
        Assert.True(acctChange.GetProperty("changed").GetBoolean());
        Assert.False(acctChange.TryGetProperty("from", out _));
        var bankChange = Assert.Single(changes, c => c.GetProperty("field").GetString() == "BankName");
        Assert.Equal("HDFC", bankChange.GetProperty("from").GetString());
        Assert.Equal("ICICI", bankChange.GetProperty("to").GetString());

        using var deleteDoc = JsonDocument.Parse(rows[2].Payload);
        Assert.Equal(AuditActions.BankAccountDeactivated, deleteDoc.RootElement.GetProperty("action").GetString());
    }

    [Fact]
    public async Task GenericChangeCapture_TakesShopIdFromEntityRatherThanAuditContext()
    {
        // Audit context says ShopA, but the mutated entity belongs to ShopB.
        var harness = CreateHarness(activeShopId: ShopA);
        await using var context = harness.Context;

        var customer = Customer.Create(ShopB, "Neha", "9876543210", "Bengaluru", isActive: true, creditLimit: 5000m);
        context.Customers.Add(customer);
        await context.SaveChangesAsync();

        var row = Assert.Single(await context.AuditOutboxEntries.AsNoTracking().ToListAsync());
        Assert.Equal(ShopB, row.ShopId);
        using var doc = JsonDocument.Parse(row.Payload);
        Assert.Equal(ShopB.ToString("D"), doc.RootElement.GetProperty("shopId").GetString());
    }

    [Fact]
    public async Task AuditOnlyDomainEvents_AreCapturedIntoOutboxAndNotPublishedToMessageBus()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var shop = Shop.Create("Main Shop", "12 MG Road", "Bengaluru", "KA", "560001", "Asha", "9999999999", null);
        context.Shops.Add(shop);
        await context.SaveChangesAsync();

        var switched = shop.SwitchToSupplierBills(new DateOnly(2026, 12, 8));
        Assert.False(switched.IsError);
        await context.SaveChangesAsync();

        // PurchaseBasis.Changed is captured; redundant Shop.Updated is suppressed; Wolverine publishes nothing.
        var row = Assert.Single(await context.AuditOutboxEntries.AsNoTracking().ToListAsync());
        using var doc = JsonDocument.Parse(row.Payload);
        Assert.Equal(AuditActions.PurchaseBasisChanged, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal(shop.Id, row.ShopId);

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task FailedSave_ClearsStagedBufferSoSubsequentUnrelatedSaveRecordsNoStaleEvent()
    {
        var failOnce = new FailOnceInterceptor();
        var harness = CreateHarness(extraInterceptor: failOnce);
        await using var context = harness.Context;

        harness.Buffer.Stage(new StagedAuditEvent(
            ShopA,
            AuditActions.ExpiryPolicyRevised,
            AuditCategory.Settings,
            new AuditEntityRef("ExpiryPolicy", "ep-failed")));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.False(harness.Buffer.HasEvents);

        // Unrelated subsequent save must NOT pick up the stale staged event.
        var till = Till.Create(ShopA, "Counter 1", UserId, DateTimeOffset.UtcNow).Value;
        context.Tills.Add(till);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().ToListAsync();
        var row = Assert.Single(rows);
        Assert.Contains(AuditActions.TillCreated, row.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("ep-failed", row.Payload, StringComparison.Ordinal);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ConflictRetry_PreservesNonConflictedItemCreatedEventExactlyOnce()
#pragma warning restore CA1506
    {
        var failOnce = new FailOnceConcurrencyInterceptor();
        var harness = CreateHarness(extraInterceptor: failOnce);
        await using var context = harness.Context;
        var unitOfWork = new UnitOfWork(context, harness.Buffer);

        var existingItem = Item.Create(ShopA, "Sugar", "White", "kg", "BAR-S1", true, UserId);
        var inventory = Inventory.Create(ShopA, existingItem.Id, 10m, 0m, 0m, UserId).Value;
        context.Items.Add(existingItem);
        context.Inventory.Add(inventory);
        await context.SaveChangesAsync();
        harness.MessageBus.ClearReceivedCalls();

        // Simulate AddInventoryCommandHandler: new item added + inventory updated; first save hits conflict on inventory.
        var newItem = Item.Create(ShopA, "Tea", "Assam", "kg", "BAR-T1", true, UserId);
        context.Items.Add(newItem);
        inventory.AddQuantity(5m, UserId);
        failOnce.ArmConflict(context.Entry(inventory));

        var conflict = await Assert.ThrowsAnyAsync<DbUpdateConcurrencyException>(() => unitOfWork.SaveChangesAsync());
        await unitOfWork.ReloadConflictedEntitiesAsync(conflict);

        // Retry applies inventory mutation again and saves.
        inventory.AddQuantity(5m, UserId);
        await unitOfWork.SaveChangesAsync();

        var teaRows = (await context.AuditOutboxEntries.AsNoTracking().ToListAsync())
            .Where(r => r.Payload.Contains(newItem.Id.ToString("D"), StringComparison.Ordinal))
            .ToList();

        var teaRow = Assert.Single(teaRows);
        Assert.Contains(AuditActions.ItemCreated, teaRow.Payload, StringComparison.Ordinal);
        await harness.MessageBus.Received(1).PublishAsync(
            Arg.Is<ItemCreatedDomainEvent>(e => e.ItemId == newItem.Id));
    }

    [Fact]
    public void HttpAuditContext_ResolvesAllFourActorKindsAndNestedScopes()
    {
        var session = Substitute.For<ICurrentSessionContext>();
        var httpAccessor = Substitute.For<IHttpContextAccessor>();
        httpAccessor.HttpContext.Returns((HttpContext?)null);
        var actorScope = new AuditActorScope();
        var sut = new HttpAuditContext(session, httpAccessor, actorScope);

        // 1. No HTTP context & no user -> System worker default.
        Assert.Equal(AuditActorKind.System, sut.ActorKind);

        // 2. Worker scope.
        using (actorScope.UseWorker("AuditShipperWorker"))
        {
            Assert.Equal(AuditActorKind.System, sut.ActorKind);
            Assert.Equal("AuditShipperWorker", sut.Role);
        }

        // 3. Licensing /internal/** path auto-detected as Service.
        var internalHttp = new DefaultHttpContext();
        internalHttp.Request.Path = "/internal/licensing/entitlements";
        httpAccessor.HttpContext.Returns(internalHttp);
        Assert.Equal(AuditActorKind.Service, sut.ActorKind);
        Assert.Equal("licensing", sut.Role);

        // 4. Merchant HTTP request -> User with active_shop_role claim.
        var merchantHttp = new DefaultHttpContext();
        merchantHttp.Request.Path = "/api/items";
        merchantHttp.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("active_shop_role", "Manager")]));
        httpAccessor.HttpContext.Returns(merchantHttp);
        session.UserId.Returns(UserId);
        Assert.Equal(AuditActorKind.User, sut.ActorKind);
        Assert.Equal(UserId, sut.UserId);
        Assert.Equal("Manager", sut.Role);

        // 5. Device scope nested inside merchant request.
        using (actorScope.UseDevice(UserId, "Staff", "android-pos-01"))
        {
            Assert.Equal(AuditActorKind.Device, sut.ActorKind);
            Assert.Equal("android-pos-01", sut.DeviceId);
            Assert.Equal("Staff", sut.Role);
        }

        // Restored back to User after dispose.
        Assert.Equal(AuditActorKind.User, sut.ActorKind);
        Assert.Null(sut.DeviceId);

        // 6. Explicit ActorOverride wins over scope and HTTP context.
        var overrideActor = new AuditActor(AuditActorKind.User, ShopB, "Owner", null);
        Assert.Equal(overrideActor, sut.ResolveActor(overrideActor));
    }

    private static CaptureHarness CreateHarness(Guid? activeShopId = null, IInterceptor? extraInterceptor = null)
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();
        var manifest = provider.GetRequiredService<AuditManifest>();
        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();

        var buffer = new AuditStagingBuffer();
        var auditContext = Substitute.For<IAuditContext>();
        auditContext.ActiveShopId.Returns(activeShopId ?? ShopA);
        auditContext.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(call => call.ArgAt<AuditActor?>(0)
                ?? new AuditActor(AuditActorKind.User, UserId, "Owner", null));

        var interceptor = new AuditCaptureInterceptor(
            auditContext,
            buffer,
            new AuditEventWriter(fieldClassifier: classifier),
            TimeProvider.System,
            manifest,
            actionMap);

        var interceptors = extraInterceptor is null
            ? new IInterceptor[] { interceptor }
            : [interceptor, extraInterceptor];

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-capture-{Guid.NewGuid():N}")
            .AddInterceptors(interceptors)
            .Options;

        var bus = Substitute.For<IMessageBus>();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var context = new ApplicationDbContext(options, messageBus: bus, auditStagingBuffer: buffer);
#pragma warning restore CA2000
        return new CaptureHarness(context, buffer, bus);
    }

    private sealed record CaptureHarness(
        ApplicationDbContext Context,
        AuditStagingBuffer Buffer,
        IMessageBus MessageBus);

    private sealed class FailOnceInterceptor : SaveChangesInterceptor
    {
        private bool _failed;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!_failed)
            {
                _failed = true;
                throw new DbUpdateException("simulated save failure");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailOnceConcurrencyInterceptor : SaveChangesInterceptor
    {
        private EntityEntry? _conflictedEntry;

        public void ArmConflict(EntityEntry entry) => _conflictedEntry = entry;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_conflictedEntry is { } entry)
            {
                _conflictedEntry = null;
                throw new TestConcurrencyException([entry]);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class TestConcurrencyException(IReadOnlyList<EntityEntry> entries)
        : DbUpdateConcurrencyException("simulated conflict")
    {
        public override IReadOnlyList<EntityEntry> Entries => entries;
    }
}
