using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Records a signed-in contact holder's verification and opt-in, under a verified delegation.
/// </summary>
public sealed class ConfirmBillingContactSelfConsentCommandHandler(
    IBillingDelegationAccess access,
    IBillingContactStore store,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<BillingContactV1>> Handle(ConfirmBillingContactSelfConsentCommand message, CancellationToken ct)
    {
        var (delegation, contactId, request) = message;
        if (delegation.AccountId is not null
            || delegation.Action != LicenseNoticesV1.ContactSelfConsent
            || contactId == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(Errors.Billing.DelegationInvalid);
        }

        if (request.OperationKey == Guid.Empty
            || !BillingContactEmailRule.IsValidEmail(request.VerifiedEmail))
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(Errors.Notifications.ContactInvalid);
        }

        return access.ExecuteAsync(
            delegation,
            (scope, token) => store.ConfirmSelfConsentAsync(
                scope.ActorId,
                contactId,
                request,
                BillingAccountRules.StorageInstant(clocks.Status.GetUtcNow()),
                token),
            ct);
    }
}
