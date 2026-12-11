namespace Intelibill.Licensing.Application.Payments;

/// <summary>Where a paid shop link starts covering and which slot or replacement it carries.</summary>
public sealed record CarriedShopCoverage(DateTimeOffset? CoverageFrom, Guid? SlotAssignmentId, Guid? ReplacementId)
{
    public static readonly CarriedShopCoverage None = new(null, null, null);
}

/// <summary>The coverage replacement a renewal applied in its own transaction.</summary>
public sealed record AppliedCoverageReplacement(Guid ReplacementId, Guid IncomingShopId, Guid IncomingAffiliationId,
    DateTimeOffset IncomingCoverageFrom);

/// <summary>The paid term a set of shop links is written for, and the term it renews, if any.</summary>
public sealed record PaidShopLinkScope(Guid AccountId, Guid OrderId, Guid TermId, Guid? PriorTermId, bool RestoredAccess,
    AppliedCoverageReplacement? Replacement);

/// <summary>
/// Facts about one shop link, read under the billing-account and shop locks before the link is written.
/// <c>PriorLink</c> and <c>RosterHandoff</c> are present only when a renewal's prior term has such a row.
/// </summary>
public sealed record PaidShopLinkFacts(
    Guid ShopId,
    Guid AffiliationRequestId,
    bool InOrder,
    bool CurrentlyAffiliated,
    bool AffiliationUnattached,
    bool PaidElsewhere,
    bool InPriorRoster,
    bool Trialled,
    bool ConvertedOnAccount,
    bool ConvertedByOrder,
    CarriedShopCoverage? PriorLink,
    CarriedShopCoverage? RosterHandoff);

/// <summary>
/// Decides the coverage a paid shop link carries and whether the shop may be covered by the paid term at all.
/// The caller holds the billing-account lock and then each shop's coverage lock (key <c>'g' || shop_id</c>), so no
/// other account can cover the shop between these reads and the insert.
/// </summary>
public static class PaidShopCoveragePolicy
{
#pragma warning disable CA1062 // An explicit null guard on scope and shop would change exception behavior.
    /// <summary>
    /// A renewal (not a restored-access fresh start) keeps the prior term's link for the shop, else the slot handoff
    /// that put the shop on the prior roster, else the replacement this renewal applied for it. Anything else starts
    /// with the term.
    /// </summary>
    public static CarriedShopCoverage Carry(PaidShopLinkScope scope, PaidShopLinkFacts shop)
    {
        if (scope.PriorTermId is null || scope.RestoredAccess)
        {
            return CarriedShopCoverage.None;
        }

        if (shop.PriorLink is { } link)
        {
            return link;
        }

        if (shop.RosterHandoff is { } handoff)
        {
            return handoff;
        }

        return scope.Replacement is { } r && r.IncomingShopId == shop.ShopId && r.IncomingAffiliationId == shop.AffiliationRequestId
            ? new(r.IncomingCoverageFrom, null, r.ReplacementId)
            : CarriedShopCoverage.None;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on carried and scope and shop would change exception behavior.
    /// <summary>
    /// The shop must be on the order under its current affiliation. A first purchase needs a shop no paid term holds
    /// and whose affiliation is attached to no other term (unless that term handed the shop off). A renewal keeps only
    /// the prior roster, or the replacement it applied. A shop that ever trialled must have converted that trial.
    /// </summary>
    public static bool Admits(PaidShopLinkScope scope, PaidShopLinkFacts shop, CarriedShopCoverage carried)
    {
        var renewal = scope.PriorTermId is not null;
        if (!shop.InOrder || !shop.CurrentlyAffiliated || !renewal && !shop.AffiliationUnattached)
        {
            return false;
        }

        if (!renewal && shop.PaidElsewhere)
        {
            return false;
        }

        if (renewal && carried.ReplacementId is null && !shop.InPriorRoster)
        {
            return false;
        }

        return !shop.Trialled || (renewal ? shop.ConvertedOnAccount : shop.ConvertedByOrder);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on carried would change exception behavior.
    /// <summary>The window the link must not share with another paid coverage of the same shop.</summary>
    public static DateTimeOffset WindowStart(DateTimeOffset termStartsAt, CarriedShopCoverage carried) =>
        carried.CoverageFrom is { } from && from > termStartsAt ? from : termStartsAt;
#pragma warning restore CA1062
}
