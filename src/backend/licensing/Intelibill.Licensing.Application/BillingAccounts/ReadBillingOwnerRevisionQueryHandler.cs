using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads the owner revision an invitation issue must name, under the verified delegation.</summary>
public sealed class ReadBillingOwnerRevisionQueryHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingOwnerRevisionV1>> Handle(ReadBillingOwnerRevisionQuery message, CancellationToken cancellationToken)
    {
        var delegation = message.Proof;
        return access.ExecuteAsync<BillingOwnerRevisionV1>(delegation, async (scope, ct) =>
            new BillingOwnerRevisionV1(await store.OwnerRevisionAsync(delegation.AccountId!.Value, scope.ActorId, ct)),
            cancellationToken);
    }
}
