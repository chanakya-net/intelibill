using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads an order's quote, or recovers the quote an operation key created or accepted, for its actor.</summary>
public sealed class ReadCheckoutOrderQueryHandler(IBillingDelegationAccess access, ICheckoutOrderStore store)
{
    public Task<ErrorOr<CheckoutQuoteV1>> Handle(ReadCheckoutOrderQuery message, CancellationToken ct)
    {
        var (proof, account, id, operation) = message;
        return access.ExecuteAsync<CheckoutQuoteV1>(proof, async (_, token) =>
        {
            if (operation is not (null or "create" or "accept"))
            {
                return Errors.Billing.CheckoutNotFound;
            }

            var acceptance = operation == "accept" ? await store.FindAcceptanceAsync(account, id, token) : null;
            if (operation == "accept" && acceptance?.ActorId != proof.ActorId)
            {
                return Errors.Billing.CheckoutNotFound;
            }

            var retained = await store.FindAsync(account, acceptance?.OrderId ?? id, operation == "create", token);
            if (retained is not null && !await store.MayAccessQuoteAsync(retained.Quote, proof.ActorId, token))
            {
                return Errors.Billing.AccountAccessDenied;
            }

            return retained is not null && (operation != "create" || retained.ActorId == proof.ActorId)
                ? retained.Quote : Errors.Billing.CheckoutNotFound;
        }, ct);
    }
}
