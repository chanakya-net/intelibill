using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Lists an order's payment confirmations under live payment authority.</summary>
public sealed class ListPaymentConfirmationsQueryHandler(IManualPaymentStore admins, PaymentConfirmationReads reads)
{
    public Task<ErrorOr<PaymentConfirmationV1[]>> Handle(ListPaymentConfirmationsQuery message, CancellationToken ct)
    {
        var (caller, account, order, after) = message;
        return admins.InManualScopeAsync<PaymentConfirmationV1[]>(caller, (account, order), false, false,
            (_, token) => reads.ListAsync(account, order, after, token), ct);
    }
}
