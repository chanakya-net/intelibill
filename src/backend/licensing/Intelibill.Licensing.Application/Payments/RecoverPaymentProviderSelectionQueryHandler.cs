using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Recovers the caller's own provider selection receipt under live payment authority and recent MFA.</summary>
public sealed class RecoverPaymentProviderSelectionQueryHandler(IPaymentProviderRoutingStore store)
{
    public Task<ErrorOr<PaymentProviderSelectionReceipt>> Handle(RecoverPaymentProviderSelectionQuery message, CancellationToken ct)
    {
        var (caller, key) = message;
        return store.InAuthorityAsync<PaymentProviderSelectionReceipt>(caller, true, async (_, token) =>
            await store.OperationAsync(key, token) is { Receipt: var prior } && prior.AdminId == caller.AdminId
                ? prior : Errors.PaymentProvider.OperationMissing, ct);
    }
}
