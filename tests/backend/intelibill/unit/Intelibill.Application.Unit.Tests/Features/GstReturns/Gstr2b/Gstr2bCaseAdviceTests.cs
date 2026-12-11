using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr2b;

public sealed class Gstr2bCaseAdviceTests
{
    [Theory]
    [InlineData(Gstr2bMatchOutcome.Matched, Gstr2bItcAvailability.Available, null, null, ImsAdvice.Accept)]
    [InlineData(Gstr2bMatchOutcome.Matched, Gstr2bItcAvailability.Unknown, null, null, ImsAdvice.NoAction)]
    [InlineData(Gstr2bMatchOutcome.OnlyInBooks, null, null, null, ImsAdvice.NoAction)]
    [InlineData(Gstr2bMatchOutcome.GstinMismatch, Gstr2bItcAvailability.Available, Gstr2bCaseAction.LinkToBill,
        null, ImsAdvice.Pending)]
    [InlineData(Gstr2bMatchOutcome.Matched, Gstr2bItcAvailability.Available, Gstr2bCaseAction.MarkIneligible,
        Gstr2bIneligibilityReason.Section175, ImsAdvice.NoAction)]
    [InlineData(Gstr2bMatchOutcome.OnlyIn2B, Gstr2bItcAvailability.Available, Gstr2bCaseAction.MarkIneligible,
        Gstr2bIneligibilityReason.NotOurInvoice, ImsAdvice.Reject)]
    [InlineData(Gstr2bMatchOutcome.OnlyIn2B, Gstr2bItcAvailability.Available, Gstr2bCaseAction.MarkIneligible,
        Gstr2bIneligibilityReason.GoodsNotReceived, ImsAdvice.Pending)]
    public void AdviceUsesPortalAvailabilityAndCaseDecision(
        Gstr2bMatchOutcome outcome,
        Gstr2bItcAvailability? eligibility,
        Gstr2bCaseAction? resolution,
        Gstr2bIneligibilityReason? reason,
        ImsAdvice expected)
    {
        var portal = eligibility is { } availability
            ? new Gstr2bPortalAdviceContext(availability, false)
            : (Gstr2bPortalAdviceContext?)null;
        Assert.Equal(expected, ImsAdviceRules.Advise(outcome, portal, resolution, reason).Advice);
    }

    [Fact]
    public void MatchedReverseChargeHasNoImsAction()
    {
        var portal = new Gstr2bPortalAdviceContext(Gstr2bItcAvailability.Available, ReverseCharge: true);
        Assert.Equal(ImsAdvice.NoAction, ImsAdviceRules.Advise(Gstr2bMatchOutcome.Matched, portal, null, null).Advice);
    }

    [Fact]
    public void OnlyAnInvoiceMissingFromBooksCanUseNewBillAction()
    {
        foreach (var outcome in Enum.GetValues<Gstr2bMatchOutcome>())
        {
            Assert.Equal(outcome == Gstr2bMatchOutcome.OnlyIn2B, Gstr2bCaseActionPolicy.IsAllowed(outcome, Gstr2bCaseAction.BookNewBill));
        }

        Assert.Empty(Gstr2bCaseActionPolicy.AllowedActions(Gstr2bMatchOutcome.Matched));
        Assert.False(Gstr2bCaseActionPolicy.IsAllowed(Gstr2bMatchOutcome.OnlyIn2B, Gstr2bCaseAction.AutoResolved));
    }
}
