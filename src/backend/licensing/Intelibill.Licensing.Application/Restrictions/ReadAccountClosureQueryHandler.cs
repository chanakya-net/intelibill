using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The account's closure, or the billing owner's own live proposal to close it.</summary>
public sealed class ReadAccountClosureQueryHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock,
    ClosureProposalViews views)
{
    public Task<ErrorOr<AccountClosureStateV1>> Handle(ReadAccountClosureQuery message, CancellationToken ct)
    {
        var (proof, account) = message;
        return access.ExecuteAsync<AccountClosureStateV1>(proof, async (scope, token) =>
        {
            var revision = await store.BillingOwnerRevisionAsync(account, scope.ActorId, token);
            if (revision is null)
            {
                return Errors.Billing.AccountAccessDenied;
            }

            var closed = await store.ReadAccountClosureAsync(account, token);
            if (closed is not null)
            {
                return new AccountClosureStateV1(null, closed);
            }

            var proposal = await store.ProposalAsync(account, null, clock.Time.GetUtcNow(), token);
            return proposal is not null && proposal.ActorId == scope.ActorId && proposal.BillingRevision == revision
                ? new AccountClosureStateV1(await views.ViewAsync(proposal, token), null) : Errors.Closure.ProposalUnavailable;
        }, ct);
    }
}
