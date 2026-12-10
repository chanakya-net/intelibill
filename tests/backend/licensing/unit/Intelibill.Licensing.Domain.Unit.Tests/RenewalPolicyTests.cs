using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;

namespace Intelibill.Licensing.Domain.Unit.Tests;

public sealed class RenewalPolicyTests
{
    private static readonly DateTimeOffset Fulfilled = new(2028, 3, 1, 6, 30, 0, TimeSpan.Zero);

    [Fact]
    public void AFirstPurchaseStartsAtFulfilmentWithAFreshAnchorAndNoGrace()
    {
        var decision = RenewalPolicy.DetermineTerm(new(BillingPeriod.Month, Fulfilled));

        Assert.Equal(RenewalStart.Fulfilment, decision.Start);
        Assert.Equal(0, decision.Ordinal);
        Assert.Equal(Fulfilled, decision.StartsAt);
        Assert.Equal(0, decision.IncludedGraceDays);
        Assert.True(decision.EndsAt > decision.StartsAt);
    }

    [Fact]
    public void APaidPriorTermWithoutAnAnchorIsUnresolvedRatherThanGuessed()
    {
        var decision = RenewalPolicy.DetermineTerm(new(
            BillingPeriod.Month,
            Fulfilled,
            PriorBasis: SubscriptionBasis.Paid,
            PriorPaidThrough: Fulfilled));

        Assert.Equal(RenewalStart.Unresolved, decision.Start);
        Assert.Null(decision.StartsAt);
    }
}
