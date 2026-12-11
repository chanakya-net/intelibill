using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Renames the delegated actor's own live membership in the account the delegation names.</summary>
public sealed class EditBillingMemberNameCommandHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingMemberV1>> Handle(EditBillingMemberNameCommand message, CancellationToken cancellationToken)
    {
        var (delegation, request) = message;
        if (!BillingInvitationsV1.TryNormalizeDisplayName(request.DisplayName, out var name))
        {
            return Task.FromResult<ErrorOr<BillingMemberV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync<BillingMemberV1>(delegation, async (scope, ct) =>
            await store.EditOwnNameAsync(delegation.AccountId!.Value, scope.ActorId, name, ct) is { } row
                ? row : Errors.Billing.AccountAccessDenied, cancellationToken);
    }
}
