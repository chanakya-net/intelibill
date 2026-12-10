using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>Records a shop owner's notice of the account closure proposal that names the shop; a recorded notice replays.</summary>
public sealed class RecordOwnerClosureNoticeCommandHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock,
    ClosureProposalViews views)
{
    public Task<ErrorOr<OwnerClosureProposalV1>> Handle(RecordOwnerClosureNoticeCommand message, CancellationToken ct)
    {
        var (proof, shop, notice) = message;
        return access.ExecuteAsync<OwnerClosureProposalV1>(proof, async (scope, token) =>
        {
            if (notice.AccountId == Guid.Empty || notice.ProposalId == Guid.Empty || notice.OperationKey == Guid.Empty ||
                notice.ConsentId is not { } consent || consent == Guid.Empty) return ShopClosureErrors.ProposalUnavailable;
            await scope.UseAccountAsync(notice.AccountId, token);
            await store.LockAccountAsync(notice.AccountId, token);
            if (clock.Time.GetUtcNow() >= proof.ExpiresAt) return BillingDelegationErrors.Invalid;
            if (await store.FindConsentOutcomeAsync(notice, shop, scope.ActorId, notice.OperationKey, token))
            {
                var affiliated = await store.TargetsAsync(notice.AccountId, shop, token);
                if (affiliated is not [var current] || current.AffiliationRequestId != notice.AffiliationRequestId)
                    return ShopClosureErrors.ProposalUnavailable;
                var saved = await store.ProposalAsync(notice.AccountId, notice.ProposalId, clock.Time.GetUtcNow(), token);
                var target = saved?.Targets.SingleOrDefault(row =>
                    row.ShopId == shop && row.AffiliationRequestId == notice.AffiliationRequestId);
                return saved is not null && target is not null && saved.ScopeDigest == notice.ScopeDigest
                    ? new OwnerClosureProposalV1(saved.Id, saved.AccountId, saved.ScopeDigest, saved.ExpiresAt, saved.Targets.Length,
                        target, true)
                    : ShopClosureErrors.Stale;
            }
            if (notice.RecoverOnly) return ShopClosureErrors.Stale;
            var proposal = await views.ReadOwnerProposalAsync(notice.AccountId, shop, notice.AffiliationRequestId, notice.ProposalId,
                token);
            if (proposal.IsError)
                return proposal.FirstError == ShopClosureErrors.ProposalUnavailable ? ShopClosureErrors.Stale : proposal.Errors;
            if (proposal.Value.ScopeDigest != notice.ScopeDigest) return ShopClosureErrors.Stale;
            await store.RecordNoticeAsync(notice.AccountId, notice.ProposalId, shop, scope.ActorId, notice.OperationKey, token);
            return proposal.Value with { ConsentRecorded = true };
        }, ct);
    }
}
