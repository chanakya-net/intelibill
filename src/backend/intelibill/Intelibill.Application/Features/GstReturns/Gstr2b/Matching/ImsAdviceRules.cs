using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

public static class ImsAdviceRules
{
    public static (ImsAdvice Advice, string ReasonKey) Advise(
        Gstr2bMatchOutcome outcome,
        Gstr2bItcAvailability? availability,
        Gstr2bCaseAction? resolution,
        Gstr2bIneligibilityReason? reason)
    {
        if (outcome == Gstr2bMatchOutcome.OnlyInBooks || availability is null)
            return (ImsAdvice.NoAction, "NoPortalDocument");

        if (availability != Gstr2bItcAvailability.Available)
            return (ImsAdvice.NoAction, "ReviewPortalAvailability");

        if (resolution == Gstr2bCaseAction.MarkIneligible)
            return AdviseForIneligibility(reason);

        if (resolution == Gstr2bCaseAction.Defer)
            return (ImsAdvice.Pending, "Deferred");

        if (outcome == Gstr2bMatchOutcome.GstinMismatch)
            return (ImsAdvice.Pending, "VerifySupplierGstin");

        if (resolution is Gstr2bCaseAction.LinkToBill or Gstr2bCaseAction.BookNewBill)
            return (ImsAdvice.Accept, "PairConfirmed");

        return outcome == Gstr2bMatchOutcome.Matched
            ? (ImsAdvice.Accept, "Matched")
            : (ImsAdvice.Pending, "ReviewDifference");
    }

    private static (ImsAdvice Advice, string ReasonKey) AdviseForIneligibility(Gstr2bIneligibilityReason? reason) =>
        reason switch
        {
            Gstr2bIneligibilityReason.NotOurInvoice => (ImsAdvice.Reject, "NotOurInvoice"),
            Gstr2bIneligibilityReason.DuplicateClaim => (ImsAdvice.Reject, "DuplicateClaim"),
            Gstr2bIneligibilityReason.GoodsNotReceived => (ImsAdvice.Pending, "GoodsNotReceived"),
            Gstr2bIneligibilityReason.Section175 => (ImsAdvice.NoAction, "ReviewSection175"),
            _ => (ImsAdvice.NoAction, "ReviewIneligibility"),
        };
}
