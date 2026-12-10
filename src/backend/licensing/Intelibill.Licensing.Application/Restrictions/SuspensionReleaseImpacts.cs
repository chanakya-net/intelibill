using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>What releasing a suspension would restore for each shop, read for the preview and again to confirm it.</summary>
internal static class SuspensionReleaseImpacts
{
    internal static async Task<ReleaseImpact> ReadAsync(ISuspensionStore store, ISubscriptionAccessFactsReader terms,
        ISubscriptionStatusStore scope, TimeProvider clock, SavedSuspension saved, CancellationToken ct)
    {
        var at = EntitlementSnapshotsV1.Instant(clock);
        var shops = new List<ReleaseShopImpact>();
        var survivingIds = new List<Guid?>();
        foreach (var shop in await store.ReadShopsAsync(saved.AccountId, saved.ShopId, ct))
        {
            await scope.UseShopAsync(shop.ShopId, ct);
            var coverage = await terms.ReadShopAsync(shop.ShopId, ct, at);
            var term = SubscriptionStatusProjection.Choose(coverage, at, commercial: false);
            var surviving = await store.ReadSurvivingAsync(saved.AccountId, shop.ShopId, saved.Id, at, ct);
            survivingIds.Add(surviving?.Id);
            var restriction = surviving is null ? null : new ReleaseRestrictionImpact(surviving.Mode, surviving.EffectiveAt);
            shops.Add(new(shop.ShopId, shop.ShopName, shop.AffiliationId, term?.State ?? "PendingActivation",
                term?.TermId, term?.Basis, term?.StartsAt, term?.PaidThrough, term?.GraceEndsAt, term?.AccessEndsAt,
                term?.MemberAllowance, restriction));
        }
        var digest = RestrictionDigests.Hash(new { saved.Id, saved.Version, shops, survivingIds });
        return new(saved.Id, saved.Version, at, shops, digest);
    }
}
