using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

internal static class CheckoutOrderAccess
{
    internal static async Task<bool> MayAccessOrderAsync(this ICheckoutOrderStore orders, Guid account, Guid order,
        Guid actor, CancellationToken ct)
    {
        var retained = await orders.FindAsync(account, order, false, ct);
        return retained is null || await orders.MayAccessQuoteAsync(retained.Quote, actor, ct);
    }

    internal static Task<bool> MayAccessQuoteAsync(this ICheckoutOrderStore orders, CheckoutQuoteV1 quote, Guid actor,
        CancellationToken ct)
    {
        if (quote.PlanSwitch is not null)
        {
            return orders.CanPurchasePlanSwitchAsync(quote, actor, ct);
        }

        if (quote.Increase is not null)
        {
            return orders.IsIncreaseOwnerAsync(quote.AccountId, quote.OrderId, actor, ct);
        }

        if (quote.Reduction is not null)
        {
            return orders.IsReductionOwnerAsync(quote.AccountId, quote.OrderId, actor, ct);
        }

        return Task.FromResult(true);
    }
}
