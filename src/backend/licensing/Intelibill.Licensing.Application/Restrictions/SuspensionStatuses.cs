namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>A recorded suspension with its delivery and, once released, its release and that delivery.</summary>
internal static class SuspensionStatuses
{
    internal static async Task<SuspensionStatus> ReadAsync(ISuspensionStore store, SavedSuspension saved, CancellationToken ct)
    {
        var shops = await store.ReadDeliveryAsync(saved.Id, ct);
        SuspensionReleaseStatus? release = null;
        if (await store.ReadReleaseAsync(saved.AccountId, saved.Id, ct) is { } evidence)
        {
            var deliveries = await store.ReadReleaseDeliveryAsync(evidence.Id, ct);
            release = new(evidence.Id, evidence.Version, evidence.ReleasedAt, evidence.ReleasedBy,
                Propagation(deliveries), deliveries);
        }
        return new SuspensionStatus(saved.Id, saved.AccountId, saved.ShopId, saved.Version, saved.Mode,
            saved.EffectiveAt, saved.CustomerExplanation, saved.RecordedAt, Propagation(shops), shops, release);
    }

    private static string Propagation(IReadOnlyList<SuspensionDelivery> shops) => shops.Count == 0 ? "NoShops"
        : shops.Any(shop => shop.Status == "NeedsReview") ? "NeedsReview"
        : shops.All(shop => shop.Status == "Acknowledged") ? "Acknowledged" : "Pending";
}
