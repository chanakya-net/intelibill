using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>
/// Decides whether a reduction preview or a scheduled reduction agrees with what it is written from, before any row is
/// stored. A preview's header, snapshot and shop rows come from one term source; a schedule's come from its retained
/// preview, that source and the live counts of the retained shops. Agreement is decided here once instead of being
/// recomputed from the stored rows.
/// </summary>
public static class CapacityReductionEvidence
{
#pragma warning disable CA1062 // An explicit null guard on preview and source would change exception behavior.
    /// <summary>
    /// The preview names exactly the source shops and freezes the current capacity and paid interval of a paid term no
    /// renewal has superseded.
    /// </summary>
    public static bool PreviewIsComplete(CapacityReductionPreviewV1 preview, CapacityChangeSource source) =>
        CapacityChangeQuoteEvidence.NamesShops(preview.SourceShopCount, preview.SourceShopHash, source.Shops)
        && preview.TermId == source.TermId
        && source is { Basis: "Paid", Superseded: false }
        && preview.PriorCapacity == source.Capacity
        && preview.CurrentStartsAt == source.StartsAt
        && preview.CurrentPaidThrough == source.EndsAt;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on preview and retained and schedule would change exception behavior.
    /// <summary>
    /// The schedule starts <c>Scheduled</c>, names the preview's source shops and a retained subset of them whose live
    /// members fit the target allowance, carries the preview's package, counts and boundaries unchanged, and is
    /// recorded inside the preview's window.
    /// </summary>
    public static bool ScheduleIsComplete(ScheduledCapacityReductionV1 schedule, CapacityReductionPreviewV1 preview,
        CapacityChangeSourceShop[] shops, IReadOnlyCollection<Guid> retained,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed) =>
        schedule.State == "Scheduled"
        && CapacityChangeQuoteEvidence.NamesShops(schedule.SourceShopCount, schedule.SourceShopHash, shops)
        && RetainsFittingShops(schedule, shops, retained, observed)
        && CarriesPreview(schedule, preview);
#pragma warning restore CA1062

    // Every retained shop is a distinct source shop with at least one and at most the target allowance of members.
    private static bool RetainsFittingShops(ScheduledCapacityReductionV1 schedule, CapacityChangeSourceShop[] shops,
        IReadOnlyCollection<Guid> retained, IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed) =>
        retained.Count == schedule.RetainedShopCount
        && retained.Distinct().Count() == retained.Count
        && CheckoutOrdersV1.ShopHash(retained) == schedule.RetainedShopHash
        && retained.All(id => shops.Any(s => s.ShopId == id)
            && observed.TryGetValue(id, out var seen)
            && seen.ActiveMembers > 0
            && seen.ActiveMembers <= schedule.TargetMemberAllowance);

    private static bool CarriesPreview(ScheduledCapacityReductionV1 s, CapacityReductionPreviewV1 p) =>
        s.PreviewId == p.PreviewId
        && s.TermId == p.TermId
        && s.AmountPaise == p.AmountPaise
        && s.TargetPlanVersionId == p.TargetPlanVersionId
        && s.TargetCapacity == p.TargetCapacity
        && s.TargetMemberAllowance == p.TargetMemberAllowance
        && s.TargetMode == p.TargetMode
        && s.SourceShopCount == p.SourceShopCount
        && s.SourceShopHash == p.SourceShopHash
        && s.SourceHash == p.SourceHash
        && s.EffectiveAt == p.CurrentPaidThrough
        && s.RenewalEndsAt == p.RenewalEndsAt
        && s.CreatedAt >= p.CreatedAt
        && s.CreatedAt < p.ExpiresAt;
}
