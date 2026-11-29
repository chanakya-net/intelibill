using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The rules a checkout order must meet before it is written, without a database. They replace the checkout triggers
/// dropped by <c>MoveCheckoutRulesToApplication</c>; the P03 and P06 checkout tests prove the writers end to end.
/// </summary>
public sealed class CheckoutOrderEvidenceTests
{
    private static readonly DateTimeOffset Now = P0210Fixture.Start;
    private static readonly Guid Account = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid ShopA = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly Guid ShopB = Guid.Parse("20000000-0000-4000-8000-000000000002");
    private static readonly Guid Incoming = Guid.Parse("20000000-0000-4000-8000-000000000003");
    private static readonly Guid Term = Guid.Parse("30000000-0000-4000-8000-000000000001");
    private static readonly CheckoutTrialSource Trial = new(ShopA, Guid.Parse("40000000-0000-4000-8000-000000000001"), 2,
        Now.AddDays(10));

    [Fact]
    public void FirstPurchaseFreezingEveryTrialIsComplete()
    {
        var source = Source([ShopA, ShopB], trials: [Trial]);

        Assert.True(CheckoutOrderEvidence.IsComplete(FirstPurchase(source), source));
    }

    [Fact]
    public void ShopCountAndHashMustNameTheWrittenShops()
    {
        var source = Source([ShopA, ShopB]);
        var quote = FirstPurchase(source);

        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { ShopCount = 1 }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { ShopHash = CheckoutOrdersV1.ShopHash([ShopA]) }, source));
    }

    [Fact]
    public void PackageMustBeFinalInrWithCapacityForItsShops()
    {
        var source = Source([ShopA, ShopB]);
        var quote = FirstPurchase(source);

        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { Currency = "USD" }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { PriceBasis = "TaxExclusive" }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { Capacity = 1 }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { MembersPerShop = 0 }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(
            quote with { Acceptance = new(Guid.NewGuid(), 1, quote.SnapshotHash, Now) }, source));
    }

    [Fact]
    public void FreshStartMustMatchTheFrozenTrialSources()
    {
        var source = Source([ShopA, ShopB], trials: [Trial]);
        var quote = FirstPurchase(source);
        var newer = source with { Trials = [Trial with { Revision = 3 }] };

        Assert.False(CheckoutOrderEvidence.IsComplete(quote, newer));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { FreshStart = null }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(quote with { StartRule = "PriorPaidThrough" }, source));
    }

    [Fact]
    public void RenewalMustCoverTheWholeRosterButAReductionNeedNot()
    {
        var incomplete = Source([ShopA, ShopB]) with { RosterComplete = false };
        var renewal = Renewal(incomplete);
        var reduction = renewal with { Reduction = new(Guid.NewGuid(), new string('a', 64), 3, new string('b', 64)) };

        Assert.True(CheckoutOrderEvidence.IsComplete(renewal, Source([ShopA, ShopB])));
        Assert.False(CheckoutOrderEvidence.IsComplete(renewal, incomplete));
        Assert.True(CheckoutOrderEvidence.IsComplete(reduction, incomplete));
        Assert.False(CheckoutOrderEvidence.IsComplete(reduction with { TermId = null }, incomplete));
    }

    [Fact]
    public void RestoredAccessFreezesNoTrial()
    {
        var source = Source([ShopA, ShopB]);
        var restored = Renewal(source) with { StartRule = "RestoredAccess", FreshStart = source.FreshStart() };
        var trialSource = source with { Trials = [Trial] };

        Assert.True(CheckoutOrderEvidence.IsComplete(restored, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(restored with { FreshStart = trialSource.FreshStart() }, trialSource));
    }

    [Fact]
    public void ReplacementRenewsWithTheIncomingShopInPlaceOfTheOutgoingOne()
    {
        var source = Source([ShopA, ShopB]);
        var change = new CoverageReplacementOrderV1(Guid.NewGuid(), ShopB, Incoming, Guid.NewGuid(), Guid.NewGuid());
        var renewal = Renewal(source);
        var replaced = renewal with { Replacement = change, ShopHash = CheckoutOrdersV1.ShopHash([ShopA, Incoming]) };
        var alreadyNamed = Source([ShopA, ShopB, Incoming]);
        var named = renewal with
        {
            Replacement = change,
            ShopCount = 3,
            Capacity = 3,
            ShopHash = CheckoutOrdersV1.ShopHash([ShopA, Incoming, Incoming]),
        };

        Assert.True(CheckoutOrderEvidence.IsComplete(replaced, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(replaced with { StartRule = "RestoredAccess" }, source));
        Assert.False(CheckoutOrderEvidence.IsComplete(named, alreadyNamed));
    }

    private static CheckoutSource Source(Guid[] shops, CheckoutTrialSource[]? trials = null) =>
        new([.. shops.Select(id => new CheckoutSourceShop(id, "Shop", Guid.NewGuid(), null, Now, null))], null, trials);

    private static CheckoutQuoteV1 FirstPurchase(CheckoutSource source) =>
        Quote(source, null, "Fulfilment") with { FreshStart = source.FreshStart() };

    private static CheckoutQuoteV1 Renewal(CheckoutSource source) => Quote(source, Term, "PriorPaidThrough");

    private static CheckoutQuoteV1 Quote(CheckoutSource source, Guid? term, string startRule)
    {
        var shops = source.OrderShopIds(null);
        var quote = new CheckoutQuoteV1(Account, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), 1, "Fixture", "Month",
            term, shops.Length + 1, 5, shops.Length, CheckoutOrdersV1.ShopHash(shops), source.Hash(), 27000, "INR",
            "TaxInclusiveFinal", "customer-local-1", "refund-local-1", "Asia/Kolkata", "calendar-month-year/1", "renewal/1",
            startRule, Now, Now.AddMonths(1), 0, "2027-02-10T05:30:00", 0, Now, Now.AddMinutes(15), true, "");
        return quote with { SnapshotHash = CheckoutOrdersV1.SnapshotHash(quote) };
    }
}
