using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// The payment state of a checkout order, for a delegated caller who may access the order; any other caller is denied.
/// </summary>
public sealed class ReadCheckoutPaymentQueryHandler(IBillingDelegationAccess access, CheckoutPaymentStatusReader status)
{
    public Task<ErrorOr<CheckoutPaymentV1>> Handle(ReadCheckoutPaymentQuery message, CancellationToken ct)
    {
        var (proof, account, order) = message;
        return access.ExecuteAsync<CheckoutPaymentV1>(proof, async (_, token) =>
            await status.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await status.ReadAsync(account, order, token) : Errors.Billing.AccountAccessDenied, ct);
    }
}
