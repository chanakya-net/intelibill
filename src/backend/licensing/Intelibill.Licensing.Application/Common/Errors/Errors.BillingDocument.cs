using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class BillingDocument
    {
        public static Error Invalid => Error.Validation("BillingDocument.Invalid", "Check the invoice metadata and confirmation.");

        public static Error ContentInvalid => Error.Validation("BillingDocument.ContentInvalid", "Select a valid PDF.");

        public static Error ContentMismatch =>
            Error.Validation("BillingDocument.ContentMismatch", "The PDF differs from the reviewed file.");

        public static Error TooLarge => Error.Validation("BillingDocument.TooLarge", "PDFs must be no larger than 10 MiB.");

        public static Error MediaTypeUnsupported =>
            Error.Validation("BillingDocument.MediaTypeUnsupported", "Only PDF content is accepted.");

        public static Error OrderNotFound =>
            Error.NotFound("BillingDocument.OrderNotFound", "The accepted order was not found for this account.");

        public static Error PredecessorNotFound =>
            Error.NotFound("BillingDocument.PredecessorNotFound", "The invoice version to supersede was not found for this order.");

        public static Error OperationNotFound => Error.NotFound("BillingDocument.OperationNotFound", "The upload was not found.");

        public static Error AlreadyAttached =>
            Error.Conflict("BillingDocument.AlreadyAttached", "An accounting invoice already exists for this order.");

        public static Error PredecessorStale => Error.Conflict(
            "BillingDocument.PredecessorStale",
            "A newer accounting invoice version already exists. Review the current invoice before superseding.");

        public static Error PayloadMismatch =>
            Error.Conflict("BillingDocument.PayloadMismatch", "This operation key belongs to different upload evidence.");

        public static Error PreviewStale =>
            Error.Conflict("BillingDocument.PreviewStale", "Review the order and invoice again before attaching.");

        public static Error VersionCursorInvalid =>
            Error.Validation("BillingDocument.Invalid", "The version cursor must be greater than one.");
    }
}
