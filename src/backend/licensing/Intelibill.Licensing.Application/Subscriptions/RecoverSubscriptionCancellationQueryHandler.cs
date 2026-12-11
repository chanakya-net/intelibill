using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>Replays the caller's scheduled cancellation from its receipt.</summary>
public sealed class RecoverSubscriptionCancellationQueryHandler(IBillingDelegationAccess access, IScheduledSubscriptionChangeStore store)
{
    public Task<ErrorOr<SubscriptionCancellationOutcomeV1>> Handle(RecoverSubscriptionCancellationQuery message, CancellationToken ct)
    {
        var (proof, account, term, key) = message;
        return access.ExecuteAsync<SubscriptionCancellationOutcomeV1>(proof, async (_, token) =>
        {
            var receipt = await store.FindReceiptAsync(account, key, token);
            return receipt is { Kind: CancellationReceipt.ScheduleKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term ? receipt.Scheduled(account, key) : Errors.Billing.CancellationNotFound;
        }, ct);
    }
}
