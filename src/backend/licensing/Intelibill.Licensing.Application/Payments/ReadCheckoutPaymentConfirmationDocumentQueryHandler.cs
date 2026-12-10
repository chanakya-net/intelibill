using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads the document of a provider confirmation of an order its actor may access.</summary>
public sealed class ReadCheckoutPaymentConfirmationDocumentQueryHandler(IBillingDelegationAccess access,
    ICheckoutOrderStore orders, PaymentConfirmationReads reads)
{
    public Task<ErrorOr<PaymentConfirmationDocument>> Handle(ReadCheckoutPaymentConfirmationDocumentQuery message,
        CancellationToken ct)
    {
        var (proof, account, order, id) = message;
        return access.ExecuteAsync<PaymentConfirmationDocument>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await reads.DocumentAsync(account, order, id, token) : Errors.Billing.AccountAccessDenied, ct);
    }
}
