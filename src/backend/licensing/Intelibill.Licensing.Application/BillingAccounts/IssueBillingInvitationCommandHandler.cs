using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Issues a billing invitation for the account the verified delegation names.</summary>
public sealed class IssueBillingInvitationCommandHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingInvitationAcknowledgementV1>> Handle(IssueBillingInvitationCommand message,
        CancellationToken cancellationToken)
    {
        var (delegation, request) = message;
        if (request.OperationKey == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<BillingInvitationAcknowledgementV1>>(Errors.Billing.OperationKeyInvalid);
        }

        if (request.OwnerRevision < 1 || request.InvitedActorId == Guid.Empty || request.RequestSha256 is not { Length: 64 }
            || !request.RequestSha256.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9'))
        {
            return Task.FromResult<ErrorOr<BillingInvitationAcknowledgementV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync(delegation, (scope, ct) => store.IssueAsync(new(
            delegation.AccountId!.Value, scope.ActorId, delegation.RequestId, request, delegation.ExpiresAt), ct),
            cancellationToken);
    }
}
