using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    /// <summary>
    /// <c>Closure.AcknowledgementRequired</c> has one message per confirmation it asks for. Each message is on the wire,
    /// so the code keeps both.
    /// </summary>
    public static class Closure
    {
        public static Error ReviewChanged => Error.Conflict(ShopClosuresV1.ReviewChangedCode, "The closure scope or review changed.");

        public static Error MerchantUnavailable =>
            Error.Failure("Closure.MerchantUnavailable", "A current merchant confirmation could not be verified.");

        public static Error FinancialTreatmentRequired =>
            Error.Validation("Closure.AcknowledgementRequired", "Confirm separate financial treatment.");

        public static Error ScopeConfirmationRequired =>
            Error.Validation("Closure.AcknowledgementRequired", "Confirm the exact billing account closure scope.");

        public static Error AccountClosed =>
            Error.Conflict("Closure.AccountClosed", "Operational closure is already saved for this billing account.");

        public static Error ScopeTooLarge =>
            Error.Conflict("Closure.ScopeTooLarge", "The complete account scope exceeds the closure review limit.");

        public static Error ProposalUnavailable =>
            Error.NotFound("Closure.ProposalUnavailable", "No current account closure proposal is available.");

        public static Error OwnerReviewChanged =>
            Error.Conflict(ShopClosuresV1.ReviewChangedCode, "Each affected shop owner must confirm a current review.");

        public static Error MerchantValidationUnavailable =>
            Error.Failure("Closure.MerchantUnavailable", "Closure validation is temporarily unavailable.");
    }
}
