using Intelibill.Licensing.Domain.Policies;

namespace Intelibill.Licensing.Domain.Unit.Tests;

public sealed class ProrationPolicyTests
{
    private static readonly DateTimeOffset Start = new(2028, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(10);

    [Fact]
    public void ChargesHalfOfTheDifferenceHalfwayThroughTheInterval()
    {
        var result = ProrationPolicy.Prorate(new(100_000, 200_000, Start, End, Start.AddDays(5)));

        Assert.Equal(new ProrationResult(864_000, 432_000, 100_000, 50_000), result);
    }

    [Fact]
    public void RoundsTheChargeHalfUpExactlyOnce()
    {
        // 1 paisa difference with half of the interval left is exactly 0.5 paisa, which rounds up.
        var result = ProrationPolicy.Prorate(new(0, 1, Start, End, Start.AddDays(5)));

        Assert.Equal(1, result?.ChargePaise);
    }

    [Fact]
    public void ChargesNothingForADowngrade()
    {
        var result = ProrationPolicy.Prorate(new(200_000, 100_000, Start, End, Start.AddDays(5)));

        Assert.Equal(-100_000, result?.DifferencePaise);
        Assert.Equal(0, result?.ChargePaise);
    }

    [Fact]
    public void RefusesAnEvaluationInstantOutsideTheInterval()
    {
        Assert.Null(ProrationPolicy.Prorate(new(0, 100, Start, End, End)));
        Assert.Null(ProrationPolicy.Prorate(new(0, 100, Start, End, Start.AddSeconds(-1))));
    }

    [Fact]
    public void RefusesAPriceAboveTheCatalogueMaximum()
    {
        var tooLarge = CatalogueDraftRules.MaxPaise + 1;

        Assert.Null(ProrationPolicy.Prorate(new(0, tooLarge, Start, End, Start.AddDays(1))));
    }

    [Fact]
    public void UnusedCreditIsTheGrossLessTheValueConsumed()
    {
        var credit = ProrationPolicy.UnusedCredit(100_000, Start, End, Start.AddDays(4));

        Assert.Equal(60_000, credit);
    }
}
