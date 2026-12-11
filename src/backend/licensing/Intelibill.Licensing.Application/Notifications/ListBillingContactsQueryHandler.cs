using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// A page of an account's approved billing contacts under a verified delegation.
/// </summary>
public sealed class ListBillingContactsQueryHandler(IBillingDelegationAccess access, IBillingContactStore store)
{
    public Task<ErrorOr<BillingContactsPageV1>> Handle(ListBillingContactsQuery message, CancellationToken ct)
    {
        var (delegation, accountId, after) = message;
        if (delegation.AccountId != accountId
            || delegation.Action != LicenseNoticesV1.ContactList
            || accountId == Guid.Empty
            || after == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<BillingContactsPageV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync(
            delegation,
            (_, token) => store.ListAsync(accountId, after, LicenseNoticesV1.ContactPageSize, token),
            ct);
    }
}
