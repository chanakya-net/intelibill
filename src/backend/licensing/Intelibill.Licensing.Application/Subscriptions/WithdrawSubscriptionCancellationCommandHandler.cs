using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>
/// Withdraws a scheduled cancellation strictly before its boundary by appending the next revision. Term dates,
/// paid facts, grace and account restrictions are never written: the original grace window simply applies again.
/// Authorization and the account fence run first (in <see cref="IBillingDelegationAccess"/>); a stored receipt
/// then replays before any state or clock check, so a retry after the boundary still answers the committed outcome.
/// </summary>
public sealed class WithdrawSubscriptionCancellationCommandHandler(IBillingDelegationAccess access,
    IScheduledSubscriptionChangeStore store, IEntitlementPublisher publisher, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SubscriptionCancellationWithdrawalOutcomeV1>> Handle(WithdrawSubscriptionCancellationCommand message,
        CancellationToken ct)
    {
        var (proof, account, term, request) = message;
        return access.ExecuteAsync<SubscriptionCancellationWithdrawalOutcomeV1>(proof, (_, token) =>
            AcceptAsync(proof, account, term, request, token), ct);
    }

    private async Task<ErrorOr<SubscriptionCancellationWithdrawalOutcomeV1>> AcceptAsync(VerifiedBillingDelegation proof,
        Guid account, Guid term, WithdrawSubscriptionCancellationV1 request, CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return Errors.Billing.CancellationInvalid;
        }

        var digest = SubscriptionCancellationDetails.Hash(request);
        var receipt = await store.FindReceiptAsync(account, request.OperationKey, ct);
        if (receipt is not null)
        {
            return receipt is { Kind: CancellationReceipt.WithdrawKind } && receipt.ActorId == proof.ActorId
                && receipt.TermId == term && receipt.PayloadHash == digest
                ? receipt.Withdrawn(account, request.OperationKey) : Errors.Billing.OperationPayloadMismatch;
        }

        var row = await store.ReadTermAsync(account, term, ct);
        if (row is null)
        {
            return Errors.Billing.CancellationNotFound;
        }

        var at = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        if (row.RenewedAtEnd || Scheduled(row) is not { } saved || saved.Version != request.CurrentVersion
            || saved.ChangeId != request.ChangeId || saved.EffectiveAt != request.AcceptedEffectiveAt)
        {
            return Errors.Billing.CancellationConflict;
        }

        if (at >= saved.EffectiveAt)
        {
            return Errors.Billing.CancellationEffective;
        }

        if (!SubscriptionCancellationEvidence.FitsPaidBoundary(row, await store.HasSuccessorAsync(account, term, ct),
                saved.EffectiveAt, at, saved.ShopCount))
        {
            return Errors.Billing.CancellationConflict;
        }

        var withdrawal = new CancellationWithdrawal(
            account,
            term,
            Guid.NewGuid(),
            saved.Version + 1,
            saved,
            request.OperationKey,
            digest,
            SubscriptionCancellationDetails.Hash(new { saved.ChangeId, saved.Version, saved.EffectiveAt, saved.ShopHash }),
            at);
        if (!await store.AppendWithdrawalAsync(proof, withdrawal, ct))
        {
            return Errors.Billing.CancellationConflict;
        }

        foreach (var shop in await store.ReadAssignedShopsAsync(account, term, ct))
        {
            await publisher.PublishAsync(account, shop.ShopId, ct);
        }

        return new SubscriptionCancellationWithdrawalOutcomeV1(1, account, term, request.OperationKey, saved.ChangeId,
            withdrawal.Revision, saved.EffectiveAt, at, saved.ShopCount);
    }

    // Only a cancellation still in force on complete paid evidence can be withdrawn.
    private static ScheduledSubscriptionChange? Scheduled(TermFactsRow row) =>
        SubscriptionStatusProjection.ActiveCancellation(row) is { } saved
        && SubscriptionStatusProjection.ToFacts(row) is { Evidence: TermEvidenceState.Complete, Basis: SubscriptionBasis.Paid }
            ? saved : null;
}
