using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

public sealed record ReductionTargetTerms(
    PublishedPlanTermsV1 Offer, string Period, int TargetCapacity, string TargetMode, long AmountPaise,
    BillingAnchor Anchor, int NextOrdinal, DateTimeOffset NextStartsAt, DateTimeOffset NextEndsAt);

/// <summary>
/// Pure validation rules for owner-selected renewal reductions: strictly lowers slot count or per-shop member
/// allowance without growing either, requires an explicit non-empty subset of covered shops and live counts
/// within the target allowance. Never selects shops or alters memberships automatically.
/// </summary>
public static class ScheduledChangeValidator
{
    public static bool IsReduction(int priorCapacity, int targetCapacity, int priorAllowance, int targetAllowance) =>
        targetCapacity > 0 && targetAllowance > 0 &&
        targetCapacity <= priorCapacity && targetAllowance <= priorAllowance &&
        (targetCapacity < priorCapacity || targetAllowance < priorAllowance);

#pragma warning disable CA1062 // An explicit null guard on source would change exception behavior.
    public static bool GraceEligible(CapacityChangeSource source) =>
        source.Basis == "Paid" && source.CancellationRevision % 2 == 0;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on source would change exception behavior.
    public static DateTimeOffset RenewalWindowEnd(CapacityChangeSource source) =>
        GraceEligible(source) ? source.EndsAt + GracePolicy.EligiblePaidGrace : source.EndsAt;
#pragma warning restore CA1062

    public static Error? ValidateSource(CapacityChangeSource? source, DateTimeOffset now,
        int? observedCapacity = null, int? observedAllowance = null, DateTimeOffset? observedPaidThrough = null)
    {
        if (source is null)
        {
            return Errors.Billing.CapacityReductionNotFound;
        }

        if (source.Trial)
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        if (!source.CompleteEvidence || source.Closed || source.Shops.Length == 0 || source.Shops.Length > source.Capacity ||
            source.Shops.Any(s => s.Name.Length is 0 or > CheckoutOrdersV1.MaxShopName))
        {
            return Errors.Billing.CapacityReductionNeedsReview;
        }

        if (source.Basis != "Paid" || source.MemberAllowance is not > 0 || source.PricePaise is not >= 0 ||
            source.Currency != "INR" || source.AnchorLocal is null || source.Ordinal is null ||
            source.Period is not ("Month" or "Year"))
        {
            return Errors.Billing.CapacityReductionNeedsReview;
        }

        if (source.Superseded || source.CancellationRevision % 2 == 1 || now < source.StartsAt || now >= RenewalWindowEnd(source))
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        if (observedCapacity is { } cap && cap != source.Capacity)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        if (observedAllowance is { } allow && allow != source.MemberAllowance)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        if (observedPaidThrough is { } end && end != source.EndsAt)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        return null;
    }

#pragma warning disable CA1062 // An explicit null guard on source would change exception behavior.
    public static ErrorOr<ReductionTargetTerms> ValidateTarget(CapacityChangeSource source, PublishedPlanTermsV1? offer, int targetCapacity)
    {
        if (offer is null || offer.Kind is not ("single-shop" or "multi-shop") || offer.Currency != "INR")
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        var priorAllowance = source.MemberAllowance!.Value;
        if (!IsReduction(source.Capacity, targetCapacity, priorAllowance, offer.MembersPerShop))
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        var period = source.Period!;
        var monthly = period == "Month";
        var price = CheckoutQuotePolicy.Price(offer.IncludedShops, Math.Max(0, targetCapacity - offer.IncludedShops), targetCapacity,
            monthly ? offer.MonthlyPricePaise : offer.AnnualPricePaise,
            offer.ExtraShopsOffered ? monthly ? offer.ExtraShopMonthlyPricePaise : offer.ExtraShopAnnualPricePaise : null);
        if (price is not { } full || full.Capacity != targetCapacity)
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        var billingPeriod = period == "Month" ? BillingPeriod.Month : BillingPeriod.Year;
        var anchor = new BillingAnchor(DateTime.SpecifyKind(source.AnchorLocal!.Value, DateTimeKind.Unspecified),
            BillingCalendar.Zone, billingPeriod);
        var ordinal = source.Ordinal!.Value;
        if (BillingCalendar.TryBoundary(anchor, ordinal) != source.StartsAt ||
            BillingCalendar.TryBoundary(anchor, ordinal + 1) != source.EndsAt ||
            BillingCalendar.TryBoundary(anchor, ordinal + 2) is not { } nextEnds)
        {
            return Errors.Billing.CapacityReductionNeedsReview;
        }

        var mode = targetCapacity == 1 ? "Independent" : "Grouped";
        return new ReductionTargetTerms(offer, period, targetCapacity, mode, full.Amount, anchor, ordinal + 1, source.EndsAt, nextEnds);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on these inputs would change exception behavior.
    public static Error? ValidateSelection(CapacityReductionPreviewV1 preview, CapacityChangeSource source,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> previewShops,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> liveShops, Guid[] retainedIds)
    {
        if (retainedIds.Length == 0 || retainedIds.Length > preview.TargetCapacity)
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        if (retainedIds.Any(id => !previewShops.ContainsKey(id)))
        {
            return Errors.Billing.CapacityReductionInvalid;
        }

        if (source.Shops.Length != preview.SourceShopCount || source.Hash() != preview.SourceHash ||
            source.Suspended != preview.SuspensionDisclosed)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        if (liveShops.Count != source.Shops.Length)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        var retained = new HashSet<Guid>(retainedIds);
        foreach (var shop in source.Shops)
        {
            if (!liveShops.TryGetValue(shop.ShopId, out var live) || !live.AffiliationMatched ||
                live.AffiliationRequestId != shop.RequestId)
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            if (!previewShops.TryGetValue(shop.ShopId, out var seen) || seen.AffiliationRequestId != shop.RequestId)
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            if (retained.Contains(shop.ShopId))
            {
                if (live.ActiveMembers <= 0 || live.ActiveMembers > preview.TargetMemberAllowance)
                {
                    return Errors.Billing.CapacityReductionMemberConflict;
                }

                if (live.ActiveMembers != seen.ActiveMembers || live.SeatHash != seen.SeatHash)
                {
                    return Errors.Billing.CapacityReductionSourceChanged;
                }
            }
        }
        return null;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on anchor would change exception behavior.
    public static string AnchorText(BillingAnchor anchor) =>
        anchor.LocalStart.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
#pragma warning restore CA1062

    /// <summary>
    /// The live merchant observation still matches the shops a schedule froze, under the same affiliations, and every
    /// retained shop's active members fit the target allowance. Checked again before a reduction is ordered or resolved.
    /// </summary>
    internal static Error? CheckLiveFit(ScheduledCapacityReductionV1 schedule, StoredReductionShop[] frozenShops,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> live)
    {
        if (live.Count != frozenShops.Length)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        foreach (var shop in frozenShops)
        {
            if (!live.TryGetValue(shop.ShopId, out var seen) || !seen.AffiliationMatched ||
                seen.AffiliationRequestId != shop.AffiliationRequestId)
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            if (shop.Retained && (seen.ActiveMembers <= 0 || seen.ActiveMembers > schedule.TargetMemberAllowance))
            {
                return Errors.Billing.CapacityReductionMemberConflict;
            }
        }
        return null;
    }
}
