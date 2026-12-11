using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Decides whether a checkout order agrees with the source it is written from, before any row is stored. The header
/// columns, the snapshot, the shop rows and the frozen trial sources are all written from one quote and its source,
/// so agreement is decided here once instead of being recomputed from the stored snapshot.
/// </summary>
public static class CheckoutOrderEvidence
{
    private const string Currency = "INR";
    private const string PriceBasis = "TaxInclusiveFinal";

#pragma warning disable CA1062 // An explicit null guard on quote and source would change exception behavior.
    public static bool IsComplete(CheckoutQuoteV1 quote, CheckoutSource source)
    {
        var shops = source.OrderShopIds(quote.Replacement);
        return NamesItsShops(quote, shops)
            && IsFinalPackage(quote)
            && CoversTermRoster(quote, source)
            && (quote.PlanSwitch is null && quote.StartRule != CheckoutPlanSwitchV1.Rule || source.Matches(quote))
            && FreezesTrialSources(quote, source)
            && CarriesOneChange(quote, shops);
    }
#pragma warning restore CA1062

    // shop_count and shop_hash describe exactly the shop rows written with the order.
    private static bool NamesItsShops(CheckoutQuoteV1 quote, Guid[] shops) =>
        shops.Length == quote.ShopCount
        && shops.Distinct().Count() == shops.Length
        && CheckoutOrdersV1.ShopHash(shops) == quote.ShopHash;

    private static bool IsFinalPackage(CheckoutQuoteV1 quote) =>
        quote is { Currency: Currency, PriceBasis: PriceBasis, Acceptance: null }
        && quote.Capacity >= quote.ShopCount
        && quote.Capacity <= CheckoutOrdersV1.MaxShops
        && quote.MembersPerShop is >= 1 and <= CheckoutOrdersV1.MaxShops;

    // A renewal or capacity increase names the term's whole effective roster; a reduction keeps only its retained shops.
    private static bool CoversTermRoster(CheckoutQuoteV1 quote, CheckoutSource source) =>
        quote.TermId is null || quote.Reduction is not null || source.RosterComplete;

    // A first purchase freezes the current trial of every trial shop it names; restored access freezes none.
    private static bool FreezesTrialSources(CheckoutQuoteV1 quote, CheckoutSource source)
    {
        var trials = source.Trials ?? [];
        if (quote.FreshStart is not { } fresh)
        {
            return trials.Length == 0;
        }

        if (fresh.Policy != CheckoutOrdersV1.FreshStartPolicy || fresh != source.FreshStart())
        {
            return false;
        }

        return quote.TermId is null
            ? quote.StartRule == nameof(RenewalStart.Fulfilment)
            : quote.StartRule == nameof(RenewalStart.RestoredAccess) && trials.Length == 0;
    }

    // A replacement renews from the prior paid-through date with the incoming shop in place of the outgoing one.
    private static bool CarriesOneChange(CheckoutQuoteV1 quote, Guid[] shops) => quote switch
    {
        { Reduction: not null } => quote.TermId is not null && quote.Replacement is null,
        { Replacement: { } change } => CheckoutRenewalPolicy.IsRenewal(quote)
            && shops.Contains(change.IncomingShopId)
            && !shops.Contains(change.OutgoingShopId),
        _ => true,
    };
}
