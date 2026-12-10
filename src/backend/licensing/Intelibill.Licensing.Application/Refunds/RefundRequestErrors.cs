using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

public static class RefundRequestErrors
{
    public static Error Invalid => Error.Validation(RefundRequestsV1.Invalid,
        "Provide a valid operation key, payment confirmation reference and refund reason.");
    public static Error AmountInvalid => Error.Validation(RefundRequestsV1.AmountInvalid,
        "Enter a positive whole-paise refund amount up to the remaining refundable amount.");
    public static Error PaymentNotFound => Error.NotFound(RefundRequestsV1.PaymentNotFound,
        "The verified payment confirmation was not found for this billing account.");
}
