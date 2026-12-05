using System.Data;
using System.Text.Json;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using static Intelibill.Application.Common.Licensing.LicenceOutcome;

namespace Intelibill.Integration.Tests;

[Collection(IntegrationTestGroup.Name)]
public sealed class LicenceEnforcementSwitchLicensingTests(PostgreSqlTestFixture fixture) : IAsyncLifetime
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private readonly MutableClock _clock = new(BaseTime);
    private MerchantDatabaseLease? _database;
    private static CancellationToken Ct => CancellationToken.None;

    public async ValueTask InitializeAsync() => _database = await fixture.AcquireDatabaseAsync();

    public ValueTask DisposeAsync() => _database?.DisposeAsync() ?? ValueTask.CompletedTask;

    [Fact]
    public async Task Application_db_context_has_no_pending_model_changes()
    {
        await using var owner = CreateDb(owner: true);

        Assert.False(owner.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Activation_trigger_allows_initial_set_and_refuses_clearing_changing_or_deleting()
    {
        var runtimeBinding = await SeedBoundShopAsync();
        var ownerBinding = await SeedBoundShopAsync();
        var switchOff = new MutableOptionsMonitor<LicensingEnforcementOptions>(new());

        await using (var db = CreateDb())
        {
            await ApplySnapshotAsync(db, runtimeBinding, switchOff, shopRevision: 1);
            await ApplySnapshotAsync(db, ownerBinding, switchOff, shopRevision: 1);
        }

        var activatedAt = BaseTime.AddMinutes(2);
        await using (var runtime = CreateDb())
        {
            await using var tx = await BeginScopedAsync(runtime, runtimeBinding.ShopId);
            Assert.Equal(1, await runtime.Database.ExecuteSqlAsync($"""
                UPDATE public.shop_license_states
                SET enforcement_activated_at = {activatedAt}
                WHERE shop_id = {runtimeBinding.ShopId}
                """, Ct));
            Assert.Equal(1, await runtime.Database.ExecuteSqlAsync($"""
                UPDATE public.shop_license_states
                SET state = 'Active'
                WHERE shop_id = {runtimeBinding.ShopId}
                """, Ct));
            await tx.CommitAsync(Ct);
        }

        await using (var runtime = CreateDb())
        {
            await AssertImmutabilityRefusedAsync(runtime, runtimeBinding.ShopId, $"""
                UPDATE public.shop_license_states SET enforcement_activated_at = NULL
                WHERE shop_id = {runtimeBinding.ShopId}
                """, scopeToShop: true);
            await AssertImmutabilityRefusedAsync(runtime, runtimeBinding.ShopId, $"""
                UPDATE public.shop_license_states SET enforcement_activated_at = {activatedAt.AddMinutes(5)}
                WHERE shop_id = {runtimeBinding.ShopId}
                """, scopeToShop: true);
            await AssertImmutabilityRefusedAsync(runtime, runtimeBinding.ShopId, $"""
                DELETE FROM public.shop_license_states WHERE shop_id = {runtimeBinding.ShopId}
                """, scopeToShop: true);
        }

        await using (var owner = CreateDb(owner: true))
        {
            Assert.Equal(1, await owner.Database.ExecuteSqlAsync($"""
                UPDATE public.shop_license_states
                SET enforcement_activated_at = {activatedAt}
                WHERE shop_id = {ownerBinding.ShopId}
                """, Ct));
            await AssertImmutabilityRefusedAsync(owner, ownerBinding.ShopId, $"""
                UPDATE public.shop_license_states SET enforcement_activated_at = NULL
                WHERE shop_id = {ownerBinding.ShopId}
                """, scopeToShop: false);
            await AssertImmutabilityRefusedAsync(owner, ownerBinding.ShopId, $"""
                UPDATE public.shop_license_states SET enforcement_activated_at = {activatedAt.AddMinutes(5)}
                WHERE shop_id = {ownerBinding.ShopId}
                """, scopeToShop: false);
            await AssertImmutabilityRefusedAsync(owner, ownerBinding.ShopId, $"""
                DELETE FROM public.shop_license_states WHERE shop_id = {ownerBinding.ShopId}
                """, scopeToShop: false);
        }
    }

    [Fact]
    public async Task Projection_activates_new_and_superseded_shops_and_retains_activation_after_pause()
    {
        var priorObserveOnly = await SeedBoundShopAsync();
        var enabledShop = await SeedBoundShopAsync();
        var postPauseShop = await SeedBoundShopAsync();
        var options = new MutableOptionsMonitor<LicensingEnforcementOptions>(new() { EnforcementEnabled = false });

        await using var db = CreateDb();
        var initialAck = await ApplySnapshotAsync(db, priorObserveOnly, options, shopRevision: 1);
        Assert.Equal("Applied", initialAck.Outcome);
        Assert.Null(initialAck.EnforcementActivatedAt);
        Assert.Null(await ReadActivatedAtAsync(priorObserveOnly.ShopId));

        options.CurrentValue = new() { EnforcementEnabled = true };
        _clock.Now = BaseTime.AddMinutes(5);
        var enabledEventId = Guid.NewGuid();
        var enabledSnapshot = Snapshot(enabledShop, shopRevision: 1, eventId: enabledEventId);
        var enabledReceipt = await ApplyRawAsync(db, enabledSnapshot, options);
        var enabledAck = DeserializeAck(enabledReceipt.Acknowledgement);
        Assert.True(enabledReceipt.Changed);
        Assert.Equal(_clock.Now, enabledAck.EnforcementActivatedAt);
        Assert.Equal(_clock.Now, await ReadActivatedAtAsync(enabledShop.ShopId));

        // Replaying the same event keeps the historical inbox receipt intact.
        _clock.Now = BaseTime.AddMinutes(6);
        var replayReceipt = await ApplyRawAsync(db, enabledSnapshot, options);
        Assert.False(replayReceipt.Changed);
        Assert.Equal(enabledAck.EnforcementActivatedAt, DeserializeAck(replayReceipt.Acknowledgement).EnforcementActivatedAt);

        // Superseded snapshot (same revision with matching facts) activates a previously observe-only shop once.
        _clock.Now = BaseTime.AddMinutes(7);
        var supersededReceipt = await ApplyRawAsync(
            db,
            Snapshot(priorObserveOnly, shopRevision: 1, verifiedAt: BaseTime.AddMinutes(-1)),
            options);
        var supersededAck = DeserializeAck(supersededReceipt.Acknowledgement);
        Assert.True(supersededReceipt.Changed);
        Assert.Equal("Applied", supersededAck.Outcome);
        Assert.Equal("Superseded", supersededAck.Disposition);
        Assert.Equal(_clock.Now, supersededAck.EnforcementActivatedAt);
        Assert.Equal(_clock.Now, await ReadActivatedAtAsync(priorObserveOnly.ShopId));

        // NeedsReview snapshot never activates an unactivated shop and omits EnforcementActivatedAt.
        var conflictingShop = await SeedBoundShopAsync();
        options.CurrentValue = new() { EnforcementEnabled = false };
        await ApplySnapshotAsync(db, conflictingShop, options, shopRevision: 1);
        options.CurrentValue = new() { EnforcementEnabled = true };
        var reviewReceipt = await ApplyRawAsync(
            db,
            Snapshot(conflictingShop, shopRevision: 1, verifiedAt: _clock.Now),
            options);
        var reviewAck = DeserializeAck(reviewReceipt.Acknowledgement);
        Assert.False(reviewReceipt.Changed);
        Assert.Equal("NeedsReview", reviewAck.Outcome);
        Assert.Null(reviewAck.EnforcementActivatedAt);
        Assert.Null(await ReadActivatedAtAsync(conflictingShop.ShopId));

        // Safe pause: already-enforced shop keeps its timestamp; brand-new shop stays observe-only.
        options.CurrentValue = new() { EnforcementEnabled = false };
        _clock.Now = BaseTime.AddMinutes(10);
        var pausedUpdateAck = await ApplySnapshotAsync(db, enabledShop, options, shopRevision: 2, accountRevision: 2);
        Assert.Equal("Applied", pausedUpdateAck.Outcome);
        Assert.Equal(enabledAck.EnforcementActivatedAt, pausedUpdateAck.EnforcementActivatedAt);
        Assert.Equal(enabledAck.EnforcementActivatedAt, await ReadActivatedAtAsync(enabledShop.ShopId));

        var postPauseAck = await ApplySnapshotAsync(db, postPauseShop, options, shopRevision: 1);
        Assert.Equal("Applied", postPauseAck.Outcome);
        Assert.Null(postPauseAck.EnforcementActivatedAt);
        Assert.Null(await ReadActivatedAtAsync(postPauseShop.ShopId));
    }

    [Fact]
    public async Task Projection_clamps_applied_at_to_existing_activation_when_clock_steps_backward()
    {
        var binding = await SeedBoundShopAsync();
        var options = new MutableOptionsMonitor<LicensingEnforcementOptions>(new() { EnforcementEnabled = true });

        await using var db = CreateDb();
        _clock.Now = BaseTime.AddMinutes(5);
        var initialAck = await ApplySnapshotAsync(db, binding, options, shopRevision: 1, accountRevision: 1);
        Assert.Equal("Applied", initialAck.Outcome);
        Assert.Equal(BaseTime.AddMinutes(5), initialAck.EnforcementActivatedAt);

        // Simulate a backward NTP step: current clock is earlier than the persisted activation instant.
        _clock.Now = BaseTime.AddMinutes(4).AddSeconds(30);
        var skewedAck = await ApplyRawAsync(
            db,
            Snapshot(binding, shopRevision: 2, accountRevision: 2, verifiedAt: BaseTime.AddMinutes(4).AddSeconds(20)),
            options);
        var ack = DeserializeAck(skewedAck.Acknowledgement);

        Assert.Equal("Applied", ack.Outcome);
        Assert.Equal(BaseTime.AddMinutes(5), ack.EnforcementActivatedAt);
        Assert.Equal(BaseTime.AddMinutes(5), ack.AppliedAt);
        Assert.True(ack.EnforcementActivatedAt <= ack.AppliedAt);
        Assert.Equal(BaseTime.AddMinutes(5), await ReadActivatedAtAsync(binding.ShopId));
    }

    [Fact]
    public async Task Activation_sweep_activates_existing_observe_only_projections_idempotently()
    {
        await GrantSweepRoutineAsync();
        var first = await SeedBoundShopAsync();
        var second = await SeedBoundShopAsync();
        var options = new MutableOptionsMonitor<LicensingEnforcementOptions>(new() { EnforcementEnabled = false });

        await using (var db = CreateDb())
        {
            await ApplySnapshotAsync(db, first, options, shopRevision: 1);
            await ApplySnapshotAsync(db, second, options, shopRevision: 1);
        }

        await using (var scoped = CreateDb())
        {
            await using var tx = await BeginScopedAsync(scoped, first.ShopId);
            var hidden = await scoped.Database.SqlQuery<Guid>(
                $"SELECT shop_id AS \"Value\" FROM public.pending_shop_enforcement_activations()").ToListAsync(Ct);
            Assert.Empty(hidden);
        }

        await using (var db = CreateDb())
        {
            var sweep = CreateSweep(db, options);
            Assert.Equal(0, await sweep.ActivatePendingAsync(Ct));
            Assert.Null(await ReadActivatedAtAsync(first.ShopId));
            Assert.Null(await ReadActivatedAtAsync(second.ShopId));

            options.CurrentValue = new() { EnforcementEnabled = true };
            _clock.Now = BaseTime.AddMinutes(12);
            Assert.Equal(2, await sweep.ActivatePendingAsync(Ct));
            Assert.Equal(_clock.Now, await ReadActivatedAtAsync(first.ShopId));
            Assert.Equal(_clock.Now, await ReadActivatedAtAsync(second.ShopId));

            _clock.Now = BaseTime.AddMinutes(20);
            Assert.Equal(0, await sweep.ActivatePendingAsync(Ct));
            Assert.Equal(BaseTime.AddMinutes(12), await ReadActivatedAtAsync(first.ShopId));
            Assert.Equal(BaseTime.AddMinutes(12), await ReadActivatedAtAsync(second.ShopId));
        }
    }

    [Fact]
    public async Task Fence_and_suspension_reader_enforce_when_switch_is_on_and_retain_after_pause()
    {
        var unprojectedShop = await SeedUnboundShopAsync();
        var suspendedShop = await SeedBoundShopAsync();
        var options = new MutableOptionsMonitor<LicensingEnforcementOptions>(new() { EnforcementEnabled = false });

        await using (var db = CreateDb())
        {
            var suspended = Snapshot(
                suspendedShop,
                shopRevision: 1,
                state: "Suspended",
                suspension: new CustomerSuspensionV1("Trading", BaseTime.AddMinutes(-1), "Overdue invoice"));
            await ApplyRawAsync(db, suspended, options);
        }

        // Unprojected shop: observe-only when off; enforced when on.
        await using (var db = CreateDb())
        {
            await using var tx = await BeginScopedAsync(db, unprojectedShop);
            var fenceOff = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock, options);
            var offDecision = (await fenceOff.EnterAsync(unprojectedShop, LicenceAction.NewTrading, Ct)).Value.Decision;
            Assert.False(offDecision.Enforced);

            options.CurrentValue = new() { EnforcementEnabled = true };
            var onDecision = (await fenceOff.EnterAsync(unprojectedShop, LicenceAction.NewTrading, Ct)).Value.Decision;
            var setupDecision = (await fenceOff.EnterAsync(unprojectedShop, LicenceAction.BasicShopSetup, Ct)).Value.Decision;
            var billingDecision = (await fenceOff.EnterAsync(unprojectedShop, LicenceAction.Billing, Ct)).Value.Decision;
            Assert.True(onDecision.Enforced);
            Assert.Equal(Blocked, onDecision.Outcome);
            Assert.Equal("Licence.VerificationUnavailable", onDecision.Denial?.Code);
            Assert.True(setupDecision.Enforced);
            Assert.Equal(RequiresOwnerSetup, setupDecision.Outcome);
            Assert.True(billingDecision.Enforced);
            Assert.Equal(Allowed, billingDecision.Outcome);
        }

        // Suspended shop: SuspensionAccessReader enforces when switch is on and stays enforced after activation + pause.
        options.CurrentValue = new() { EnforcementEnabled = false };
        await using (var db = CreateDb())
        {
            await using var tx = await BeginScopedAsync(db, suspendedShop.ShopId);
            var reader = CreateSuspensionReader(db, options);
            Assert.Null(await reader.ReadActiveShopDenialAsync(suspendedShop.ShopId, LicenceAction.NewTrading, Ct));

            options.CurrentValue = new() { EnforcementEnabled = true };
            var denialWhenOn = await reader.ReadActiveShopDenialAsync(suspendedShop.ShopId, LicenceAction.NewTrading, Ct);
            Assert.Equal("Licence.TradingRestricted", denialWhenOn?.Code);
        }

        // Activate suspended shop, then pause switch -> suspension stays enforced.
        await GrantSweepRoutineAsync();
        await using (var db = CreateDb())
        {
            var sweep = CreateSweep(db, options);
            Assert.Equal(1, await sweep.ActivatePendingAsync(Ct));
        }

        options.CurrentValue = new() { EnforcementEnabled = false };
        await using (var db = CreateDb())
        {
            await using var tx = await BeginScopedAsync(db, suspendedShop.ShopId);
            var reader = CreateSuspensionReader(db, options);
            var denialAfterPause = await reader.ReadActiveShopDenialAsync(suspendedShop.ShopId, LicenceAction.NewTrading, Ct);
            Assert.Equal("Licence.TradingRestricted", denialAfterPause?.Code);

            var fence = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock, options);
            var lease = await fence.EnterAsync(suspendedShop.ShopId, LicenceAction.NewTrading, Ct);
            Assert.True(lease.Value.Decision.Enforced);
            Assert.Equal("Licence.TradingRestricted", lease.Value.Decision.Denial?.Code);
        }
    }

    private SuspensionAccessReader CreateSuspensionReader(
        ApplicationDbContext db,
        IOptionsMonitor<LicensingEnforcementOptions> options) =>
        new(
            db,
            new LicenceActionPolicy(),
            _clock,
            new TenantWriteScope(db),
            new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            options);

    private ShopEnforcementActivationSweep CreateSweep(
        ApplicationDbContext db,
        IOptionsMonitor<LicensingEnforcementOptions> options)
    {
        var fence = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock, options);
        var projection = new EntitlementProjectionStore(db, _clock, fence, enforcementOptions: options);
        return new ShopEnforcementActivationSweep(db, projection, options, _clock);
    }

    private static async Task AssertImmutabilityRefusedAsync(
        ApplicationDbContext db,
        Guid shopId,
        FormattableString sql,
        bool scopeToShop)
    {
        await using var tx = scopeToShop
            ? await BeginScopedAsync(db, shopId)
            : await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(sql, Ct));
        Assert.Equal("55000", exception.SqlState);
    }

    private async Task<DateTimeOffset?> ReadActivatedAtAsync(Guid shopId)
    {
        await using var owner = CreateDb(owner: true);
        return await owner.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT enforcement_activated_at AS "Value"
            FROM public.shop_license_states
            WHERE shop_id = {shopId}
            """).SingleOrDefaultAsync(Ct);
    }

    private async Task GrantSweepRoutineAsync()
    {
        await using var owner = CreateDb(owner: true);
        await owner.Database.ExecuteSqlRawAsync(
            "GRANT EXECUTE ON FUNCTION public.pending_shop_enforcement_activations() TO intelibill_app;",
            Ct);
    }

    private async Task<EntitlementAcknowledgementV1> ApplySnapshotAsync(
        ApplicationDbContext db,
        Binding binding,
        IOptionsMonitor<LicensingEnforcementOptions> options,
        long shopRevision,
        long accountRevision = 1)
    {
        var receipt = await ApplyRawAsync(db, Snapshot(binding, shopRevision, accountRevision: accountRevision), options);
        return DeserializeAck(receipt.Acknowledgement);
    }

    private async Task<EntitlementProjectionReceipt> ApplyRawAsync(
        ApplicationDbContext db,
        EntitlementSnapshotV1 snapshot,
        IOptionsMonitor<LicensingEnforcementOptions> options)
    {
        var now = _clock.GetUtcNow();
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(
            Guid.NewGuid(),
            "test-key",
            "test-public-key",
            now,
            now.AddMinutes(1),
            SignedServiceAssertion.Digest(body),
            "fixture-verified-assertion");
        var fence = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock, options);
        var store = new EntitlementProjectionStore(db, _clock, fence, enforcementOptions: options);
        var result = await store.ApplyWithChangeAsync(snapshot, body, proof, Ct);
        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        return result.Value;
    }

    private EntitlementSnapshotV1 Snapshot(
        Binding binding,
        long shopRevision,
        Guid? eventId = null,
        string state = "Active",
        CustomerSuspensionV1? suspension = null,
        DateTimeOffset? verifiedAt = null,
        long accountRevision = 1)
    {
        var verified = verifiedAt ?? _clock.Now.AddMinutes(-1);
        return new EntitlementSnapshotV1(
            1,
            EntitlementSnapshotsV1.PolicyVersion,
            eventId ?? Guid.NewGuid(),
            binding.AccountId,
            binding.ShopId,
            binding.RequestId,
            new AccountRestrictionSnapshotV1(accountRevision, verified, "Unrestricted", null),
            new ShopEntitlementSnapshotV1(
                shopRevision,
                verified,
                state,
                binding.TermId,
                "Paid",
                BaseTime.AddDays(-5),
                BaseTime.AddDays(25),
                BaseTime.AddDays(25),
                2,
                3,
                suspension));
    }

    private static EntitlementAcknowledgementV1 DeserializeAck(byte[] bytes) =>
        JsonSerializer.Deserialize<EntitlementAcknowledgementV1>(bytes, EntitlementSnapshotsV1.Json)!;

    private async Task<Guid> SeedUnboundShopAsync()
    {
        await using var owner = CreateDb(owner: true);
        var shop = Shop.Create("Switch Test Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        owner.Add(shop);
        await owner.SaveChangesAsync(Ct);
        return shop.Id;
    }

    private async Task<Binding> SeedBoundShopAsync()
    {
        await using var owner = CreateDb(owner: true);
        var shop = Shop.Create("Switch Bound Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        var user = User.CreateWithEmail($"switch-test-{Guid.NewGuid():N}@fixture.test", "fixture", "Fixture", "Owner");
        var membership = ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, isDefault: true);
        owner.AddRange(shop, user, membership);
        await owner.SaveChangesAsync(Ct);

        var binding = new Binding(shop.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var now = _clock.GetUtcNow();
        foreach (var kind in new[] { "Granted", "Accepted" })
        {
            await owner.Database.ExecuteSqlAsync($"""
                INSERT INTO public.shop_affiliation_consent_events (id, shop_id, account_id, request_id,
                    actor_id, membership_id, authority_version, operation_key, kind, recorded_at, term_id,
                    shop_name, owner_name, request_expires_at)
                VALUES ({Guid.NewGuid()}, {binding.ShopId}, {binding.AccountId}, {binding.RequestId},
                    {user.Id}, {membership.Id}, {membership.AuthorityVersion}, {Guid.NewGuid()}, {kind}, {now},
                    {binding.TermId}, {shop.Name}, {"Fixture Owner"}, {now.AddDays(15)})
                """, Ct);
        }

        return binding;
    }

    private static async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginScopedAsync(
        ApplicationDbContext db,
        Guid shopId)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
        await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {shopId.ToString("D")}, true)", Ct);
        return transaction;
    }

    private string MigratorConnection =>
        (_database ?? throw new InvalidOperationException("Database lease not initialized.")).MigratorConnectionString;

    private ApplicationDbContext CreateDb(bool owner = false) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(owner ? MigratorConnection : RestrictedRuntimeRole.ConnectionStringFor(MigratorConnection))
            .UseSnakeCaseNamingConvention()
            .Options);

    private sealed record Binding(Guid ShopId, Guid AccountId, Guid RequestId, Guid TermId);

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class MutableOptionsMonitor<T>(T initial) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; set; } = initial;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
