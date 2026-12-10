using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

public sealed class ScheduleCancellationHandler(IBillingDelegationAccess access, IScheduledSubscriptionChangeStore store,
    IEntitlementPublisher publisher, TimeProvider clock, SubscriptionCancellationDetails details)
{
    public Task<ErrorOr<SubscriptionCancellationDetailV1>> ReadAsync(VerifiedBillingDelegation proof, Guid account,
        Guid term, Guid? after, CancellationToken ct) =>
        access.ExecuteAsync<SubscriptionCancellationDetailV1>(proof, (_, token) =>
            details.ReadDetailAsync(account, term, after, commercial: true, savedOnly: false, token), ct);

    public Task<ErrorOr<SubscriptionCancellationOutcomeV1>> ScheduleAsync(VerifiedBillingDelegation proof, Guid account,
        Guid term, ScheduleSubscriptionCancellationV1 request, CancellationToken ct) =>
        access.ExecuteAsync<SubscriptionCancellationOutcomeV1>(proof, (_, token) =>
            AcceptAsync(proof, account, term, request, token), ct);

    public Task<ErrorOr<SubscriptionCancellationOutcomeV1>> RecoverAsync(VerifiedBillingDelegation proof, Guid account,
        Guid term, Guid key, CancellationToken ct) =>
        access.ExecuteAsync<SubscriptionCancellationOutcomeV1>(proof, async (_, token) =>
        {
            var receipt = await store.FindReceiptAsync(account, key, token);
            return receipt is { Kind: CancellationReceipt.ScheduleKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term ? receipt.Scheduled(account, key) : SubscriptionCancellationErrors.Missing;
        }, ct);

    private async Task<ErrorOr<SubscriptionCancellationOutcomeV1>> AcceptAsync(VerifiedBillingDelegation proof, Guid account,
        Guid term, ScheduleSubscriptionCancellationV1 request, CancellationToken ct)
    {
        if (!request.IsValid()) return SubscriptionCancellationErrors.Invalid;
        var digest = SubscriptionCancellationDetails.Hash(request);
        var receipt = await store.FindReceiptAsync(account, request.OperationKey, ct);
        if (receipt is not null)
            return receipt is { Kind: CancellationReceipt.ScheduleKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term && receipt.PayloadHash == digest
                ? receipt.Scheduled(account, request.OperationKey) : BillingAccountErrors.PayloadMismatch;

        var row = await store.ReadTermAsync(account, term, ct);
        if (row is null) return SubscriptionCancellationErrors.Missing;
        var at = SubscriptionStatusProjection.EvaluationInstant(clock);
        var source = await details.ReadSourceAsync(row, at, ct);
        var current = row.Cancellation?.Version ?? 0;
        if (source is null || request.ExpectedVersion != current || request.AcceptedEffectiveAt != row.EndsAt
            || request.SourceHash != source.SourceHash || request.AffectedShopSetHash != source.ShopHash
            || request.AffectedShopCount != source.Shops.Length
            || !SubscriptionCancellationEvidence.FitsPaidBoundary(row, await store.HasSuccessorAsync(account, term, ct), row.EndsAt,
                at, source.Shops.Length))
            return SubscriptionCancellationErrors.Conflict;

        var change = Guid.NewGuid();
        if (!await store.AppendAsync(proof, source, change, current + 1, request.OperationKey, digest, at, ct))
            return SubscriptionCancellationErrors.Conflict;
        foreach (var shop in source.Shops)
            await publisher.PublishAsync(account, shop.ShopId, ct);
        return new SubscriptionCancellationOutcomeV1(1, account, term, request.OperationKey,
            new(change, current + 1, row.EndsAt, SubscriptionCancellationsV1.Policy), source.Shops.Length);
    }
}
