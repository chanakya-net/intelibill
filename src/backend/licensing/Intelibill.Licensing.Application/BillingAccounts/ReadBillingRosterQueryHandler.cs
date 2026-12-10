using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads one page of the roster of the account the verified delegation names.</summary>
public sealed class ReadBillingRosterQueryHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingRosterV1>> Handle(ReadBillingRosterQuery message, CancellationToken cancellationToken)
    {
        var (delegation, after) = message;
        return access.ExecuteAsync<BillingRosterV1>(delegation,
            async (scope, ct) => await store.RosterAsync(delegation.AccountId!.Value, scope.ActorId, after, ct),
            cancellationToken);
    }
}
