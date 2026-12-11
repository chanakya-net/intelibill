using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Recovers the caller's own manual payment receipt for an order under live payment authority.</summary>
public sealed class RecoverManualPaymentQueryHandler(IManualPaymentStore store)
{
    public Task<ErrorOr<ManualPaymentReceipt>> Handle(RecoverManualPaymentQuery message, CancellationToken ct)
    {
        var (caller, account, order, key) = message;
        return store.InManualScopeAsync<ManualPaymentReceipt>(caller, (account, order), true, false, async (_, token) =>
        {
            var prior = await store.FindManualAsync(account, key, true, token);
            return prior is not null && prior.OrderId == order && prior.Receipt.AdminId == caller.AdminId
                ? prior.Receipt : Errors.ManualPayment.OperationNotFound;
        }, ct);
    }
}
