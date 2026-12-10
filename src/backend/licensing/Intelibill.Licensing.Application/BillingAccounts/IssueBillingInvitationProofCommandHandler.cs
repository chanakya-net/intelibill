using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Issues the delegated actor a one-use proof for an invitation addressed to it.</summary>
public sealed class IssueBillingInvitationProofCommandHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingInvitationProofV1>> Handle(IssueBillingInvitationProofCommand message,
        CancellationToken cancellationToken)
    {
        var (delegation, invitationId) = message;
        return access.ExecuteAsync(delegation,
            (scope, ct) => store.ProofAsync(scope, invitationId, delegation.ExpiresAt, ct), cancellationToken);
    }
}
