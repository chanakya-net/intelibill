using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>
/// Decides whether a capacity-change quote agrees with the term source it is written from, before any row is stored.
/// The header columns, the snapshot and the shop rows are all written from the one quote and source, so agreement is
/// decided here once instead of being recomputed from the stored rows.
/// </summary>
public static class CapacityChangeQuoteEvidence
{
    private const string Currency = "INR";

#pragma warning disable CA1062 // An explicit null guard on quote and source would change exception behavior.
    /// <summary>
    /// The quote names exactly the source shops, prices in INR, and freezes the current capacity and paid interval of a
    /// term no paid renewal or trial conversion has superseded.
    /// </summary>
    public static bool IsComplete(CapacityChangeQuoteV1 quote, CapacityChangeSource source) =>
        NamesShops(quote.ShopCount, quote.ShopHash, source.Shops)
        && quote.Currency == Currency
        && quote.TermId == source.TermId
        && !source.Superseded
        && quote.PriorCapacity == source.Capacity
        && quote.IntervalStartsAt == source.StartsAt
        && quote.PaidThrough == source.EndsAt;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on shops would change exception behavior.
    /// <summary>
    /// <paramref name="count"/> and <paramref name="hash"/> describe exactly the distinct shops written with the header.
    /// </summary>
    public static bool NamesShops(int count, string hash, CapacityChangeSourceShop[] shops) =>
        shops.Length == count
        && shops.Select(s => s.ShopId).Distinct().Count() == shops.Length
        && CheckoutOrdersV1.ShopHash(shops.Select(s => s.ShopId)) == hash;
#pragma warning restore CA1062
}
