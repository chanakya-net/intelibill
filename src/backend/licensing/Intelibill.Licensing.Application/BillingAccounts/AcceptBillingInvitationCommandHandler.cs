using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Accepts an invitation for the delegated actor with its one-use token and display name.</summary>
public sealed class AcceptBillingInvitationCommandHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
    public Task<ErrorOr<BillingAccountV1>> Handle(AcceptBillingInvitationCommand message, CancellationToken cancellationToken)
    {
        var (delegation, invitationId, request) = message;
        if (request.ExpectedInvitationRevision != 1 || request.Token is not { Length: BillingInvitationsV1.TokenLength }
            || !request.Token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            || !BillingInvitationsV1.TryNormalizeDisplayName(request.DisplayName, out var name))
        {
            return Task.FromResult<ErrorOr<BillingAccountV1>>(Errors.Billing.InvitationUnavailable);
        }

        return access.ExecuteAsync(delegation, (scope, ct) => store.AcceptAsync(scope, invitationId, delegation.RequestId,
            request with { DisplayName = name }, delegation.ExpiresAt, ct), cancellationToken);
    }
}
