using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The refusals of merchant-delegated shop and account closures. <c>Closure.AcknowledgementRequired</c> has a message
/// for each confirmation it asks for, as it always had.
/// </summary>
public static class ShopClosureErrors
{
    public static Error Stale => Error.Conflict(ShopClosuresV1.ReviewChangedCode, "The closure scope or review changed.");

    public static Error MerchantUnavailable => Error.Failure("Closure.MerchantUnavailable",
        "A current merchant confirmation could not be verified.");

    public static Error FinancialTreatmentRequired => Error.Validation("Closure.AcknowledgementRequired",
        "Confirm separate financial treatment.");

    public static Error ScopeConfirmationRequired => Error.Validation("Closure.AcknowledgementRequired",
        "Confirm the exact billing account closure scope.");

    public static Error AccountClosed => Error.Conflict("Closure.AccountClosed",
        "Operational closure is already saved for this billing account.");

    public static Error ScopeTooLarge => Error.Conflict("Closure.ScopeTooLarge",
        "The complete account scope exceeds the closure review limit.");

    public static Error ProposalUnavailable => Error.NotFound("Closure.ProposalUnavailable",
        "No current account closure proposal is available.");
}
