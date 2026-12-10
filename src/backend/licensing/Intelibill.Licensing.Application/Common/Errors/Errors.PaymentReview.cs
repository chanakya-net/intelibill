using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class PaymentReview
    {
        public static Error CaseNotFound => Error.NotFound("PaymentReview.CaseNotFound", "The payment case is unavailable.");

        public static Error OperationNotFound => Error.NotFound("PaymentReview.OperationNotFound", "The payment decision is unavailable.");

        public static Error InvalidDecision =>
            Error.Validation("PaymentReview.InvalidDecision", "Choose a decision and provide a reason and evidence.");

        public static Error CaseVersionConflict =>
            Error.Conflict("PaymentReview.CaseVersionConflict", "The payment review changed. Refresh and review the evidence again.");

        public static Error OperationPayloadMismatch =>
            Error.Conflict("PaymentReview.OperationPayloadMismatch", "This operation key already has different evidence.");

        public static Error RecoveryUnavailable =>
            Error.Conflict("PaymentReview.RecoveryUnavailable", "The original accepted terms cannot currently be recovered.");
    }
}
