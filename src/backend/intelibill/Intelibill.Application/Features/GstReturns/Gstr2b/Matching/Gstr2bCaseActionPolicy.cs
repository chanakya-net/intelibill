using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

public static class Gstr2bCaseActionPolicy
{
    private static readonly IReadOnlyList<Gstr2bCaseAction> CommonActions = Array.AsReadOnly<Gstr2bCaseAction>(
        [Gstr2bCaseAction.LinkToBill, Gstr2bCaseAction.MarkIneligible, Gstr2bCaseAction.Defer, Gstr2bCaseAction.FlagSupplier]);

    private static readonly IReadOnlyList<Gstr2bCaseAction> MissingBookActions =
        Array.AsReadOnly<Gstr2bCaseAction>([.. CommonActions, Gstr2bCaseAction.BookNewBill]);

    public static IReadOnlyList<Gstr2bCaseAction> AllowedActions(Gstr2bMatchOutcome outcome) => outcome switch
    {
        Gstr2bMatchOutcome.OnlyIn2B => MissingBookActions,
        Gstr2bMatchOutcome.MatchedWithDifference or Gstr2bMatchOutcome.OnlyInBooks
            or Gstr2bMatchOutcome.DuplicateIn2B or Gstr2bMatchOutcome.GstinMismatch => CommonActions,
        _ => [],
    };

    public static bool IsAllowed(Gstr2bMatchOutcome outcome, Gstr2bCaseAction action) =>
        AllowedActions(outcome).Contains(action);
}
