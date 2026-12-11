using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Previews fulfilment under live payment authority and the account lock, without requiring recent MFA or writing.
/// </summary>
public sealed class PreviewManualPaymentCommandHandler(IManualPaymentStore store, ManualPaymentInputs inputs,
    FulfilPaidOrderOperation fulfilment)
{
    public Task<ErrorOr<ManualPaymentPreview>> Handle(PreviewManualPaymentCommand message, CancellationToken ct)
    {
        var (caller, account, order, command) = message;
        return store.InManualScopeAsync<ManualPaymentPreview>(caller, (account, order), false, true, async (_, token) =>
        {
            var input = await inputs.ValidateAsync(account, order, command, token);
            if (input.IsError)
            {
                return input.Errors;
            }

            var (quote, receiving, _) = input.Value;
            var decision = await fulfilment.DecideAsync(quote, BillingAccountRules.StorageInstant(command!.ReceivedAt), token);
            return new ManualPaymentPreview(await inputs.OrderViewAsync(quote, null, token), receiving,
                command!.ReceivedAt, decision.Reduction is not null ? "ReductionPending"
                    : decision.Increase is not null ? "CapacityPending" : decision.ReviewReason,
                decision.Term?.StartsAt, decision.Term?.EndsAt);
        }, ct);
    }
}
