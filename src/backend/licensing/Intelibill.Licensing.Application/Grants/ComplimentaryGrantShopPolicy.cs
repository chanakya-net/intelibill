using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// A named shop's coverage just before its grant link is written: whether it is still affiliated to the account
/// through the frozen affiliation request, whether another complimentary window of the account overlaps the new one,
/// and whether a courtesy-bridge exception other than the one being applied is in flight (Preparing, Consuming or
/// Aborting) and would cover it inside the new window.
/// </summary>
public sealed record GrantShopCoverage(Guid ShopId, bool Affiliated, bool GrantOverlaps, bool CourtesyBridgeInFlight);

/// <summary>
/// The rule every complimentary grant writer applies to its named shops, under the billing-account fence and each
/// shop's coverage lock (<c>'g' || shop_id</c>, shop order), so no concurrent grant, paid link or courtesy bridge can
/// slip between the check and the insert.
/// </summary>
public static class ComplimentaryGrantShopPolicy
{
#pragma warning disable CA1062 // An explicit null guard on shops would change exception behavior.
    public static Error? Check(IReadOnlyList<GrantShopCoverage> shops, int named) =>
        shops.Count != named || shops.Any(shop => !shop.Affiliated) ? Errors.Grant.ShopNotAffiliated
        : shops.Any(shop => shop.GrantOverlaps || shop.CourtesyBridgeInFlight) ? Errors.Grant.Overlap
        : null;
#pragma warning restore CA1062
}
