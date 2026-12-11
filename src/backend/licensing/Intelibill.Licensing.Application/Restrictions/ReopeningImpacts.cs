using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// What reopening a closed shop would restore: its coverage and surviving restrictions, read for the preview and again
/// under the account lock. Member names feed the impact digest, so they must not change.
/// </summary>
internal static class ReopeningImpacts
{
    internal static async Task<ReopeningImpact> ReadAsync(
        ISubscriptionStatusStore scope,
        ISubscriptionAccessFactsReader terms,
        ISuspensionStore suspensions,
        TimeProvider lifecycleClock,
        (Guid Account, ReopeningTarget Target) reopening,
        CancellationToken ct)
    {
        var (account, target) = reopening;
        var at = EntitlementSnapshotsV1.Instant(lifecycleClock);
        await scope.UseShopAsync(target.ShopId, ct);
        var coverage = SubscriptionStatusProjection.Choose(await terms.ReadShopAsync(target.ShopId, ct, at), at, commercial: false);
        var adequate = coverage is { State: "Active", EvidenceState: "Complete", Basis: not (null or "Trial") } &&
            coverage.AccessEndsAt > at;
        var surviving = await suspensions.ReadSurvivingAsync(account, target.ShopId, Guid.Empty, at, ct);
        var restriction = surviving is null ? null : new ReleaseRestrictionImpact(surviving.Mode, surviving.EffectiveAt);
        var accountRestriction = await suspensions.ReadVersionAsync(account, null, ct);
        var shopRestriction = await suspensions.ReadVersionAsync(account, target.ShopId, ct);
        var digest = RestrictionDigests.Hash(new
        {
            account,
            target,
            coverage,
            surviving?.Id,
            restriction,
            accountRestriction.Version,
            ShopRestrictionVersion = shopRestriction.Version,
        });
        return new(target.ClosureId, target.ClosureScope, target.ClosedAt, target.ShopId, target.ShopName,
            target.AffiliationRequestId, target.Version, at, coverage, adequate, target.OtherActiveClosures, restriction, digest);
    }
}
