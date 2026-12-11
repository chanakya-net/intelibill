using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class CheckoutPlanSwitchEvidenceTests
{
    private static readonly DateTimeOffset April = new(2027, 4, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Term = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();

    [Theory]
    [InlineData(30, 10, 30000, 20000)]
    [InlineData(31, 10, 30000, 20323)]
    [InlineData(366, 183, 50001, 25000)]
    [InlineData(28, 0, 12345, 12345)]
    public void CreditsTheActualIntervalAfterRoundingConsumedPaise(int days, int usedDays, int gross, int expected)
    {
        Assert.Equal(expected, ProrationPolicy.UnusedCredit(gross, April, April.AddDays(days), April.AddDays(usedDays)));
    }

    [Fact]
    public void BoundsExcludeTheExpiredTermAndChargeTheFirstFractionalSecond()
    {
        var end = April.AddSeconds(10);
        Assert.Equal(9L, ProrationPolicy.UnusedCredit(10, April, end, April.AddTicks(10)));
        Assert.Null(ProrationPolicy.UnusedCredit(10, April, end, end));
        Assert.Null(ProrationPolicy.UnusedCredit(10, April, end, April.AddSeconds(-1)));
    }

    [Fact]
    public void SourceMustStillProveTheReceiptRosterPackageAndUnconsumedCredit()
    {
        var source = Source();
        var quote = Quote(source);
        var prior = source.Prior!;
        Assert.True(source.Matches(quote));
        Assert.False(source.Matches(quote with { DevelopmentFixture = false }));
        Assert.False((source with { Prior = prior with { DevelopmentFixture = false } }).Matches(quote));
        Assert.True(CheckoutOrderEvidence.IsComplete(quote, source));
        Assert.False((source with { RosterComplete = false }).Matches(quote));
        Assert.False((source with { Prior = prior with { SwitchFundingPaise = null } }).Matches(quote));
        Assert.False((source with { Prior = prior with { SwitchFundingPaise = 25000 } }).Matches(quote));
        Assert.False((source with { Prior = prior with { CancellationRevision = 1 } }).Matches(quote));
        Assert.False((source with { Prior = prior with { ActiveReductionId = Guid.NewGuid() } }).Matches(quote));
        Assert.False((source with { Prior = prior with { RefundAccessEndsAt = April.AddDays(12) } }).Matches(quote));
        Assert.False((source with { Prior = prior with { PlanVersionId = Guid.NewGuid() } }).Matches(quote));
        Assert.False((source with { Prior = prior with { MemberAllowance = 6 } }).Matches(quote));
        Assert.False((source with { Prior = prior with { PricePaise = 29999 } }).Matches(quote));
        Assert.False(source.Matches(quote with { AmountPaise = 30001, PlanSwitch = quote.PlanSwitch! with { CreditPaise = 19999 } }));
    }

    [Fact]
    public void SnapshotBindsEverySwitchFieldAndRequiresOnePositiveNetCharge()
    {
        var quote = Quote(Source());
        var change = quote.PlanSwitch!;
        var hash = CheckoutOrdersV1.SnapshotHash(quote);
        foreach (var other in new[]
        {
            change with { PriorPricePaise = 30001 }, change with { CreditPaise = 10000 }, change with { NewPricePaise = 49000 },
            change with { PriorStartsAt = April.AddDays(1) }, change with { PriorEndsAt = April.AddDays(29) },
        })
        {
            Assert.NotEqual(hash, CheckoutOrdersV1.SnapshotHash(quote with { PlanSwitch = other }));
        }

        Assert.False(CheckoutPlanSwitchV1.MatchesQuote(quote with { PlanSwitch = null }));
        Assert.False(CheckoutPlanSwitchV1.MatchesQuote(quote with { StartRule = "PriorPaidThrough" }));
        Assert.False(CheckoutPlanSwitchV1.MatchesQuote(quote with { AmountPaise = 0, PlanSwitch = change with { NewPricePaise = 20000 } }));
        Assert.False(CheckoutPlanSwitchV1.MatchesQuote(quote with { Increase = new("a", "b", 1, 0) }));
        Assert.False(CheckoutPlanSwitchV1.MatchesQuote(quote with { TermId = null }));
    }

    private static CheckoutSource Source() => new([new(Shop, "Shop", Guid.NewGuid(), Term, April, April.AddMonths(1))],
        new(April, April.AddMonths(1), 1, "Paid", "Month", BillingCalendar.LocalStart(April), 0, BillingCalendar.Version,
            GracePolicy.Version, 0, PlanVersionId: Guid.NewGuid(), MemberAllowance: 5, PricePaise: 30000, SwitchFundingPaise: 30000,
            DevelopmentFixture: true));

    private static CheckoutQuoteV1 Quote(CheckoutSource source)
    {
        var created = April.AddDays(10);
        return new(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), 1, "Package", "Year", Term,
            3, 6, 1, CheckoutOrdersV1.ShopHash([Shop]), source.PlanSwitchHash(), 30000, "INR", "TaxInclusiveFinal", "terms", "refund",
            BillingCalendar.Zone, BillingCalendar.Version, RenewalPolicy.Version, CheckoutPlanSwitchV1.Rule, created, created.AddYears(1),
            0, "2027-04-11T05:30:00", 0, created, created.AddMinutes(15), true, "",
            PlanSwitch: new(30000, 20000, 50000, April, April.AddMonths(1)));
    }
}
