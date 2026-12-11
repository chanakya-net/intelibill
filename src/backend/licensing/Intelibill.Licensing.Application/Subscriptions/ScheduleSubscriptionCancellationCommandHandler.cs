using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>
/// Schedules a term's cancellation at its paid boundary, judged with the status clock, once the owner confirms the
/// current source and affected shops; a stored receipt replays first.
/// </summary>
public sealed class ScheduleSubscriptionCancellationCommandHandler(IBillingDelegationAccess access,
    IScheduledSubscriptionChangeStore store, IEntitlementPublisher publisher, SubscriptionStatusClocks clocks,
    SubscriptionCancellationDetails details)
{
    public Task<ErrorOr<SubscriptionCancellationOutcomeV1>> Handle(ScheduleSubscriptionCancellationCommand message,
        CancellationToken ct)
    {
        var (proof, account, term, request) = message;
        return access.ExecuteAsync<SubscriptionCancellationOutcomeV1>(proof, (_, token) =>
            AcceptAsync(proof, account, term, request, token), ct);
    }

    private async Task<ErrorOr<SubscriptionCancellationOutcomeV1>> AcceptAsync(VerifiedBillingDelegation proof, Guid account,
        Guid term, ScheduleSubscriptionCancellationV1 request, CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return Errors.Billing.CancellationInvalid;
        }

        var digest = SubscriptionCancellationDetails.Hash(request);
        var receipt = await store.FindReceiptAsync(account, request.OperationKey, ct);
        if (receipt is not null)
        {
            return receipt is { Kind: CancellationReceipt.ScheduleKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term && receipt.PayloadHash == digest
                ? receipt.Scheduled(account, request.OperationKey) : Errors.Billing.OperationPayloadMismatch;
        }

        var row = await store.ReadTermAsync(account, term, ct);
        if (row is null)
        {
            return Errors.Billing.CancellationNotFound;
        }

        var at = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        var source = await details.ReadSourceAsync(row, at, ct);
        var current = row.Cancellation?.Version ?? 0;
        if (source is null || request.ExpectedVersion != current || request.AcceptedEffectiveAt != row.EndsAt
            || request.SourceHash != source.SourceHash || request.AffectedShopSetHash != source.ShopHash
            || request.AffectedShopCount != source.Shops.Length
            || !SubscriptionCancellationEvidence.FitsPaidBoundary(row, await store.HasSuccessorAsync(account, term, ct), row.EndsAt,
                at, source.Shops.Length))
        {
            return Errors.Billing.CancellationConflict;
        }

        var change = Guid.NewGuid();
        if (!await store.AppendAsync(proof, source, (change, current + 1), (request.OperationKey, digest), at, ct))
        {
            return Errors.Billing.CancellationConflict;
        }

        foreach (var shop in source.Shops)
        {
            await publisher.PublishAsync(account, shop.ShopId, ct);
        }

        return new SubscriptionCancellationOutcomeV1(1, account, term, request.OperationKey,
            new(change, current + 1, row.EndsAt, SubscriptionCancellationsV1.Policy), source.Shops.Length);
    }
}
