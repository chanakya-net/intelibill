using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The merchant's account subscription status read through a verified delegation naming the account, whose
/// transaction already holds the actor's live Owner/Manager membership.
/// </summary>
public sealed class ReadCustomerAccountStatusQueryHandler(
    IBillingDelegationAccess access,
    ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks,
    IEntitlementSynchronizationReader synchronization)
{
    public Task<ErrorOr<AccountSubscriptionStatusV1>> Handle(ReadCustomerAccountStatusQuery message, CancellationToken ct)
    {
        var (delegation, account, after) = message;
        if (delegation.AccountId != account || delegation.Action != SubscriptionStatusV1.AccountRead || after == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<AccountSubscriptionStatusV1>>(Errors.Billing.DelegationInvalid);
        }

        // The delegation transaction already holds the actor's live Owner/Manager membership FOR SHARE.
        return access.ExecuteAsync<AccountSubscriptionStatusV1>(delegation, async (_, token) =>
        {
            var at = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            var rows = await reader.ReadAccountAsync(account, after, SubscriptionStatusV1.PageSize + 1, token);
            var sync = await synchronization.ReadPageAsync(account, rows, token);
            var enforced = sync.Values.Any(item => item.EnforcementActivatedAt is not null)
                || await synchronization.HasEnforcedShopAsync(account, token);
            return SubscriptionStatusProjection.Account(account, at, rows, commercial: true, sync, enforced);
        }, ct);
    }
}
