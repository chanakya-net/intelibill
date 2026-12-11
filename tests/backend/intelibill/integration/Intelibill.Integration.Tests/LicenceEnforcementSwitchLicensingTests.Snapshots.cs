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

public sealed partial class LicenceEnforcementSwitchLicensingTests
{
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

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private EntitlementSnapshotV1 Snapshot(
        Binding binding,
        long shopRevision,
        Guid? eventId = null,
        string state = "Active",
        CustomerSuspensionV1? suspension = null,
        DateTimeOffset? verifiedAt = null,
        long accountRevision = 1)
#pragma warning restore IB1004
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
