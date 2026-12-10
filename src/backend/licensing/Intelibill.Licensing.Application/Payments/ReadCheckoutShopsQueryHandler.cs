using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Pages the shops an order covers, or the shops a new order can cover, under live billing membership.</summary>
public sealed class ReadCheckoutShopsQueryHandler(IBillingDelegationAccess access, ICheckoutOrderStore store)
{
    public Task<ErrorOr<CheckoutShopPageV1>> Handle(ReadCheckoutShopsQuery message, CancellationToken ct)
    {
        var (proof, account, order, after) = message;
        return access.ExecuteAsync<CheckoutShopPageV1>(proof, async (_, token) =>
        {
            if (after == Guid.Empty)
                return CheckoutOrderErrors.Invalid;
            if (order is { } id)
            {
                var retained = await store.FindAsync(account, id, false, token);
                if (retained is null)
                    return CheckoutOrderErrors.Missing;
                if (!await store.MayAccessQuoteAsync(retained.Quote, proof.ActorId, token))
                    return BillingDelegationErrors.Denied;
            }
            return await store.PageAsync(account, order, after, token);
        }, ct);
    }
}
