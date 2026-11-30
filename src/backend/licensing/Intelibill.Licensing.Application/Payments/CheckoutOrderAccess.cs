namespace Intelibill.Licensing.Application.Payments;

internal static class CheckoutOrderAccess
{
    internal static async Task<bool> MayAccessOrderAsync(this ICheckoutOrderStore orders, Guid account, Guid order, Guid actor, CancellationToken ct)
    {
        var retained = await orders.FindAsync(account, order, false, ct);
        if (retained?.Quote.Increase is not null && !await orders.IsIncreaseOwnerAsync(account, order, actor, ct))
            return false;
        return retained?.Quote.Reduction is null || await orders.IsReductionOwnerAsync(account, order, actor, ct);
    }
}
