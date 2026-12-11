using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Payment
    {
        public static Error FulfilmentCoverageInvalid =>
            Error.Conflict("Payment.FulfilmentCoverageInvalid", "A shop in this order can no longer be covered by the paid term.");

        public static Error FulfilmentTrialChanged =>
            Error.Conflict("Payment.FulfilmentTrialChanged", "A trial this order converts changed after the order was accepted.");

        public static Error FulfilmentEvidenceIncomplete =>
            Error.Conflict("Payment.FulfilmentEvidenceIncomplete", "The paid term does not match its order and payment evidence.");
    }
}
