using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Coverage
    {
        public static Error ReplacementInvalid => Error.Validation("Coverage.ReplacementInvalid");

        public static Error ExceptionInvalid => Error.Validation(
            "Coverage.ExceptionInvalid",
            "Check the shops, early start, paid cutover, disposition, reason and acknowledgements.");

        public static Error ExceptionNotFound =>
            Error.NotFound("Coverage.ExceptionNotFound", "The early coverage-replacement exception could not be found.");

        public static Error ExceptionChanged => Error.Conflict(
            "Coverage.ExceptionChanged",
            "The coverage, consents, permits or grants changed. Review the latest preview before confirming.");

        public static Error ExceptionConsentsRequired => Error.Conflict(
            "Coverage.ExceptionConsentsRequired",
            "Current Billing Owner terms and both shop-owner consents are required before approval.");

        public static Error ExceptionPayloadMismatch =>
            Error.Conflict("Coverage.ExceptionPayloadMismatch", "This operation key was already used with different review details.");

        public static Error ExceptionAccessDenied => Error.Forbidden(
            "Coverage.ExceptionAccessDenied",
            "Only a Licensing Manager can review or approve early coverage-replacement exceptions.");

        public static Error ExceptionRecentMfaRequired => Error.Forbidden(
            "Coverage.ExceptionRecentMfaRequired",
            "Sign in again with recent MFA before approving or recovering an early replacement exception.");

        public static Error ExceptionBusy =>
            Error.Failure("Coverage.ExceptionBusy", "Another coverage operation is in progress for this billing account. Try again.");

        public static Error ExceptionUnavailable =>
            Error.Failure("Coverage.ExceptionUnavailable", "Coverage exception storage is temporarily unavailable.");

        public static Error SlotInvalid => Error.Validation("Coverage.SlotInvalid");

        public static Error TransferInvalid => Error.Validation(
            "Coverage.TransferInvalid",
            "Check the destination account, shop, remaining-access treatment, reason and acknowledgements.");

        public static Error TransferNotFound =>
            Error.NotFound("Coverage.TransferNotFound", "The coverage transfer request could not be found.");

        public static Error TransferChanged => Error.Conflict(
            "Coverage.TransferChanged",
            "The coverage, dates, permits or ownership changed. Review the latest details before confirming.");

        public static Error TransferConflict =>
            Error.Conflict("Coverage.TransferConflict", "This shop already has an open coverage transfer request.");

        public static Error TransferConsentInvalid =>
            Error.Conflict("Coverage.TransferConsentInvalid", "This consent cannot be recorded in its current state.");

        public static Error TransferAuthorityChanged => Error.Conflict(
            "Coverage.TransferAuthorityChanged",
            "Your billing ownership changed since this decision. Review the request and decide again.");

        public static Error TransferPurposeDenied =>
            Error.Forbidden("Coverage.TransferPurposeDenied", "Only the live owner named by this consent can decide it.");

        public static Error TransferAuthorityUnavailable =>
            Error.Failure("Coverage.TransferAuthorityUnavailable", "Shop authority could not be confirmed. Retry this decision.");

        // The merchant's signed receipt is answered with a bare status, so this code has no description of its own.
        public static Error TransferReceiptInvalid => Error.Validation("Coverage.TransferReceiptInvalid");

        // The merchant's signed events are answered with a bare status, so the three event codes below have no
        // description of their own.
        public static Error TransferEventInvalid => Error.Validation("Coverage.TransferInvalid");

        public static Error ExceptionEventInvalid => Error.Validation("Coverage.ExceptionInvalid");

        public static Error ExceptionInvalidReceipt => Error.Validation("Coverage.ExceptionInvalidReceipt");

        public static Error SlotNotFound => Error.NotFound("Coverage.SlotNotFound");

        public static Error SlotShopBusy => Error.Conflict("Coverage.SlotShopBusy");

        public static Error SlotTermUnsupported => Error.Conflict("Coverage.SlotTermUnsupported");

        public static Error SlotSourceChanged => Error.Conflict("Coverage.SlotSourceChanged");

        public static Error SlotUnavailable => Error.Conflict("Coverage.SlotUnavailable");

        public static Error SlotShopIneligible => Error.Conflict("Coverage.SlotShopIneligible");

        public static Error ReplacementChanged => Error.Conflict("Coverage.ReplacementChanged");

        public static Error ReplacementNotFound => Error.NotFound("Coverage.ReplacementNotFound");
    }
}
