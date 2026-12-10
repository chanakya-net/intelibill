using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>Proposes closing every shop of an account for its billing owner; the owner's operation key replays the proposal.</summary>
public sealed class ProposeAccountClosureCommandHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock,
    ClosureProposalViews views)
{
    public Task<ErrorOr<AccountClosureProposalV1>> Handle(ProposeAccountClosureCommand message, CancellationToken ct)
    {
        var (proof, account, input) = message;
        return access.ExecuteAsync<AccountClosureProposalV1>(proof, async (scope, token) =>
        {
            if (input.OperationKey == Guid.Empty || input.FinancialTreatment != ShopClosuresV1.FinancialTreatment)
                return ShopClosureErrors.FinancialTreatmentRequired;
            var revision = await store.BillingOwnerRevisionAsync(account, scope.ActorId, token);
            if (revision is null) return BillingDelegationErrors.Denied;
            var now = EntitlementSnapshotsV1.Instant(clock.Time);
            var prior = await store.ProposalByOperationAsync(account, input.OperationKey, token);
            if (prior is not null)
                return prior.ActorId == scope.ActorId && prior.BillingRevision == revision
                    ? await views.ViewAsync(prior, token) : ShopClosureErrors.Stale;

            if (await store.AccountClosedAsync(account, token))
                return ShopClosureErrors.AccountClosed;
            var targets = await store.TargetsAsync(account, null, token);
            if (targets.Length > ShopClosuresV1.MaxTargets)
                return ShopClosureErrors.ScopeTooLarge;
            if (targets.Length == 0)
                return ShopClosureErrors.Stale;
            var proposal = new SavedClosureProposal(Guid.NewGuid(), account, input.OperationKey, scope.ActorId, revision.Value,
                ShopClosureDigests.Digest(targets), targets, now, now.AddDays(1));
            await store.InsertProposalAsync(proposal, token);
            return await views.ViewAsync(proposal, token);
        }, ct);
    }
}
