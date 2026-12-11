using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The provider account status read. Authority is <see cref="ProviderStatusAuthority"/>'s, re-read under lock in the
/// read's provider transaction; no merchant business data is read.
/// </summary>
public sealed class ReadAccountStatusQueryHandler(ISubscriptionStatusStore store, ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks, IEntitlementSynchronizationReader synchronization)
{
    public Task<ErrorOr<AccountSubscriptionStatusV1>> Handle(ReadAccountStatusQuery query, CancellationToken ct)
    {
        var (caller, account, after) = query;
        var (statusClock, sessionClock) = clocks;
        return store.InProviderTransactionAsync<AccountSubscriptionStatusV1>(async token =>
        {
            if (account == Guid.Empty || after == Guid.Empty)
            {
                return Errors.Status.ShopNotFound;
            }

            var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            await store.UseAccountAsync(account, token);
            var rows = await reader.ReadAccountAsync(account, after, SubscriptionStatusV1.PageSize + 1, token);
            var sync = await synchronization.ReadPageAsync(account, rows, token);
            var enforced = sync.Values.Any(item => item.EnforcementActivatedAt is not null)
                || await synchronization.HasEnforcedShopAsync(account, token);
            return SubscriptionStatusProjection.Account(account, SubscriptionStatusProjection.EvaluationInstant(statusClock),
                rows, grant.Value, sync, enforced);
        }, ct);
    }
}
