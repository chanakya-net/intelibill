using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public static class PaymentConfirmationErrors
{
    public static Error Missing => Error.NotFound(PaymentConfirmationsV1.NotFound, "The payment confirmation was not found.");
}
