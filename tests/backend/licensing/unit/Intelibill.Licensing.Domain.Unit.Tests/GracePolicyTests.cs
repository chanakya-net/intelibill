using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;

namespace Intelibill.Licensing.Domain.Unit.Tests;

public sealed class GracePolicyTests
{
    private static readonly DateTimeOffset Start = new(2028, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(30);

    private static SubscriptionAccessFacts Facts(
        SubscriptionBasis basis = SubscriptionBasis.Paid,
        TermEvidenceState evidence = TermEvidenceState.Complete,
        bool renewed = false,
        ScheduledCancellation? cancellation = null) =>
        new(Start, End, evidence, basis, Cancellation: cancellation, RenewedAtEnd: renewed);

    [Fact]
    public void AnEligiblePaidTermGetsSevenDaysAfterItsEnd()
    {
        Assert.Equal(End.AddDays(7), GracePolicy.GraceEndsAt(Facts()));
    }

    [Theory]
    [InlineData(SubscriptionBasis.Trial)]
    [InlineData(SubscriptionBasis.Complimentary)]
    [InlineData(SubscriptionBasis.Temporary)]
    public void NonPaidAccessNeverGetsGrace(SubscriptionBasis basis)
    {
        Assert.Null(GracePolicy.GraceEndsAt(Facts(basis)));
    }

    [Fact]
    public void IncompleteEvidenceAndRenewedTermsNeverGetGrace()
    {
        Assert.Null(GracePolicy.GraceEndsAt(Facts(evidence: TermEvidenceState.Incomplete)));
        Assert.Null(GracePolicy.GraceEndsAt(Facts(renewed: true)));
    }

    [Fact]
    public void ACancellationEffectiveAtTheBoundaryRemovesGraceUnlessWithdrawnEarlier()
    {
        var effective = new ScheduledCancellation(End);
        var withdrawn = new ScheduledCancellation(End, End.AddHours(-1));

        Assert.Null(GracePolicy.GraceEndsAt(Facts(cancellation: effective)));
        Assert.Equal(End.AddDays(7), GracePolicy.GraceEndsAt(Facts(cancellation: withdrawn)));
    }
}
