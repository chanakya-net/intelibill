using ErrorOr;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Renders one of an order's payment confirmations under live payment authority.</summary>
public sealed class ReadPaymentConfirmationDocumentQueryHandler(IManualPaymentStore admins, PaymentConfirmationReads reads)
{
    public Task<ErrorOr<PaymentConfirmationDocument>> Handle(ReadPaymentConfirmationDocumentQuery message,
        CancellationToken ct)
    {
        var (caller, account, order, id) = message;
        return admins.InManualScopeAsync<PaymentConfirmationDocument>(caller, (account, order), false, false,
            (_, token) => reads.DocumentAsync(account, order, id, token), ct);
    }
}
