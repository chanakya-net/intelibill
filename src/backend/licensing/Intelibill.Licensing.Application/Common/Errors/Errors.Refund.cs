using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Refund
    {
        public static Error ApprovalInvalid => Error.Validation(
            "Refund.ApprovalInvalid",
            "Enter a positive whole-paise amount, a reason, one access treatment and confirm the reviewed preview.");

        public static Error RequestNotFound => Error.NotFound("Refund.RequestNotFound", "This refund request is unavailable.");

        public static Error OperationNotFound => Error.NotFound("Refund.OperationNotFound", "This approval is unavailable.");

        public static Error ApprovalPayloadMismatch =>
            Error.Conflict("Refund.ApprovalPayloadMismatch", "This approval key was already used.");

        public static Error PreviewStale =>
            Error.Conflict("Refund.PreviewStale", "The payment or its access changed after this preview. Review the current preview.");

        public static Error AlreadyDecided => Error.Conflict("Refund.AlreadyDecided", "This refund request already has a decision.");

        public static Error AmountExceedsRemaining(long remaining) => Error.Conflict(
            "Refund.AmountExceedsRemaining",
            "The amount exceeds the request or what remains refundable on the verified payment.",
            new() { ["remainingAmountPaise"] = remaining });

        public static Error AccessTreatmentUnavailable => Error.Conflict(
            "Refund.AccessTreatmentUnavailable",
            "This access treatment cannot apply to the payment's current term at that instant.");

        public static Error VerifiedPaymentMissing =>
            Error.Conflict("Refund.VerifiedPaymentMissing", "The original verified online payment for this refund cannot be read.");
    }
}
