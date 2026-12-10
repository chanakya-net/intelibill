using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed class ReadCheckoutPaymentQueryHandler(IBillingDelegationAccess access, CheckoutPaymentStatusReader status)
{
    public Task<ErrorOr<CheckoutPaymentV1>> Handle(ReadCheckoutPaymentQuery message, CancellationToken ct)
    {
        var (proof, account, order) = message;
        return access.ExecuteAsync<CheckoutPaymentV1>(proof, async (_, token) =>
            await status.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await status.ReadAsync(account, order, token) : BillingDelegationErrors.Denied, ct);
    }
}
