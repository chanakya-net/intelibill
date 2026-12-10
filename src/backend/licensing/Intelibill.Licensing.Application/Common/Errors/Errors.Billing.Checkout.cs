using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static partial class Billing
    {
        public static Error CheckoutInvalid =>
            Error.Validation(CheckoutOrdersV1.Invalid, "Choose a supported full-payment package and confirm its terms.");

        public static Error CheckoutCreditCoversPrice =>
            Error.Validation(CheckoutOrdersV1.CreditCoversPrice, CheckoutOrdersV1.CreditCoversPriceMessage);

        public static Error CheckoutNotFound => Error.NotFound(CheckoutOrdersV1.NotFound, "The quote was not found.");

        public static Error CheckoutSourceChanged =>
            Error.Conflict(CheckoutOrdersV1.SourceChanged, "The quote revision or covered shops changed.");

        public static Error CheckoutExpired => Error.Conflict(CheckoutOrdersV1.Expired, "The quote expired before acceptance.");

        public static Error CheckoutAlreadyAccepted => Error.Conflict(CheckoutOrdersV1.AlreadyAccepted, "The quote was already accepted.");

        public static Error CheckoutPaymentRequestInvalid => Error.Validation(CheckoutOrdersV1.Invalid, "The payment request is invalid.");

        public static Error PaymentUnavailable => Error.Conflict(CheckoutPaymentsV1.Unavailable, "Online payment is not available here.");

        public static Error PaymentUnsupported => Error.Conflict(CheckoutPaymentsV1.Unsupported, "This order cannot be paid online yet.");

        public static Error PaymentNotAccepted => Error.Conflict(CheckoutPaymentsV1.NotAccepted, "Accept the quote before paying.");

        public static Error PaymentAlreadyStarted =>
            Error.Conflict(CheckoutPaymentsV1.AlreadyStarted, "Payment for this order already started.");

        public static Error PaymentNotFound => Error.NotFound(CheckoutPaymentsV1.NotFound, "The payment attempt was not found.");

        public static Error PaymentStorageBusy => Error.Conflict(CheckoutPaymentsV1.Unavailable, "Payment storage is busy; try again.");

        public static Error PaymentConfirmationNotFound =>
            Error.NotFound(PaymentConfirmationsV1.NotFound, "The payment confirmation was not found.");

        public static Error RefundRequestInvalid =>
            Error.Validation(RefundRequestsV1.Invalid, "Provide a valid operation key, payment confirmation reference and refund reason.");

        public static Error RefundAmountInvalid => Error.Validation(
            RefundRequestsV1.AmountInvalid,
            "Enter a positive whole-paise refund amount up to the remaining refundable amount.");

        public static Error RefundPaymentNotFound =>
            Error.NotFound(RefundRequestsV1.PaymentNotFound, "The verified payment confirmation was not found for this billing account.");

        public static Error DocumentNotFound => Error.NotFound(BillingDocumentsV1.NotFound, "The billing document was not found.");

        public static Error DocumentIntegrityFailed =>
            Error.Failure("Billing.DocumentIntegrityFailed", "The billing document could not be verified.");
    }
}
