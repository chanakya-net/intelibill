using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>Replays the caller's cancellation withdrawal from its receipt.</summary>
public sealed class RecoverSubscriptionCancellationWithdrawalQueryHandler(
    IBillingDelegationAccess access,
    IScheduledSubscriptionChangeStore store)
{
    public Task<ErrorOr<SubscriptionCancellationWithdrawalOutcomeV1>> Handle(RecoverSubscriptionCancellationWithdrawalQuery message,
        CancellationToken ct)
    {
        var (proof, account, term, key) = message;
        return access.ExecuteAsync<SubscriptionCancellationWithdrawalOutcomeV1>(proof, async (_, token) =>
        {
            var receipt = await store.FindReceiptAsync(account, key, token);
            return receipt is { Kind: CancellationReceipt.WithdrawKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term ? receipt.Withdrawn(account, key) : Errors.Billing.CancellationNotFound;
        }, ct);
    }
}
