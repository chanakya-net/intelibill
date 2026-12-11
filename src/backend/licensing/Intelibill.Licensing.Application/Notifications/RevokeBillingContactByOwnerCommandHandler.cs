using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Revokes an account's billing contact on behalf of the account, under a verified delegation.
/// </summary>
public sealed class RevokeBillingContactByOwnerCommandHandler(
    IBillingDelegationAccess access,
    IBillingContactStore store,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<BillingContactV1>> Handle(RevokeBillingContactByOwnerCommand message, CancellationToken ct)
    {
        var (delegation, accountId, contactId, request) = message;
        if (delegation.AccountId != accountId
            || delegation.Action != LicenseNoticesV1.ContactOwnerRevoke
            || accountId == Guid.Empty
            || contactId == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(Errors.Billing.DelegationInvalid);
        }

        if (request.OperationKey == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(Errors.Notifications.ContactInvalid);
        }

        return access.ExecuteAsync(
            delegation,
            (scope, token) => store.RevokeByOwnerAsync(
                accountId,
                scope.ActorId,
                contactId,
                request.OperationKey,
                BillingAccountRules.StorageInstant(clocks.Status.GetUtcNow()),
                token),
            ct);
    }
}
