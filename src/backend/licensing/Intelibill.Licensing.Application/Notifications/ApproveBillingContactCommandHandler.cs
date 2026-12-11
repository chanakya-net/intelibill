using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Approves a commercial billing contact for an account under a verified delegation. Approval never grants billing
/// membership, login or shop data access; the holder still verifies and opts in separately.
/// </summary>
public sealed class ApproveBillingContactCommandHandler(
    IBillingDelegationAccess access,
    IBillingContactStore store,
    SubscriptionStatusClocks clocks)
{
    public async Task<ErrorOr<BillingContactV1>> Handle(ApproveBillingContactCommand message, CancellationToken ct)
    {
        var (delegation, accountId, request) = message;
        if (delegation.AccountId != accountId
            || delegation.Action != LicenseNoticesV1.ContactApprove
            || accountId == Guid.Empty)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (!IsValidApproveRequest(request))
        {
            return Errors.Notifications.ContactInvalid;
        }

        return await access.ExecuteAsync(
            delegation,
            (scope, token) => store.ApproveAsync(
                accountId,
                scope.ActorId,
                request,
                BillingAccountRules.StorageInstant(clocks.Status.GetUtcNow()),
                token),
            ct);
    }

    private static bool IsValidApproveRequest(ApproveBillingContactRequestV1 request) =>
        request.OperationKey != Guid.Empty
        && (request.MerchantUserId is null || request.MerchantUserId != Guid.Empty)
        && BillingContactEmailRule.IsValidEmail(request.Email);
}
