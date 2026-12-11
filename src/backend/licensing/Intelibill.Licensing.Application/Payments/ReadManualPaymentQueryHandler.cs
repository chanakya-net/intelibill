using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads one accepted order's manual payment view under live payment authority.</summary>
public sealed class ReadManualPaymentQueryHandler(IManualPaymentStore store, ManualPaymentInputs inputs,
    IManualPaymentEvidence evidence, CheckoutPaymentStatusReader status)
{
    public Task<ErrorOr<ManualPaymentView>> Handle(ReadManualPaymentQuery message, CancellationToken ct)
    {
        var (caller, account, order, after) = message;
        return store.InManualScopeAsync<ManualPaymentView>(caller, (account, order), false, false, async (_, token) =>
        {
            if (await inputs.AcceptedOrderAsync(account, order, token) is not { } quote)
            {
                return Errors.ManualPayment.OrderNotFound;
            }

            var payment = await status.ReadAsync(account, order, token);
            if (payment.IsError)
            {
                return payment.Errors;
            }

            return new ManualPaymentView(await inputs.OrderViewAsync(quote, after, token), evidence.Account, payment.Value,
                await store.OnlineFundsNeedReviewAsync(account, order, token), await store.ListManualAsync(account, order, token));
        }, ct);
    }
}
