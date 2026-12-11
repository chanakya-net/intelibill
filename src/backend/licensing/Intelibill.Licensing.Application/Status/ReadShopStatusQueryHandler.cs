using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The provider shop status read. Authority is <see cref="ProviderStatusAuthority"/>'s, re-read under lock in the
/// read's provider transaction; no merchant business data is read.
/// </summary>
public sealed class ReadShopStatusQueryHandler(ISubscriptionStatusStore store, ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks, IEntitlementSynchronizationReader synchronization)
{
    public Task<ErrorOr<ShopSubscriptionStatusV1>> Handle(ReadShopStatusQuery query, CancellationToken ct)
    {
        var (caller, account, shop) = query;
        var (statusClock, sessionClock) = clocks;
        return store.InProviderTransactionAsync<ShopSubscriptionStatusV1>(async token =>
        {
            if (account == Guid.Empty || shop == Guid.Empty)
            {
                return Errors.Status.ShopNotFound;
            }

            var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            await store.UseAccountAsync(account, token);
            var coverage = await reader.ReadShopAsync(shop, token);
            if (coverage is null || coverage.AccountId != account)
            {
                return Errors.Status.ShopNotFound;
            }

            var sync = await synchronization.ReadAsync(account, [shop], token);
            return SubscriptionStatusProjection.Shop(shop, SubscriptionStatusProjection.EvaluationInstant(statusClock),
                coverage, grant.Value, sync.GetValueOrDefault(shop));
        }, ct);
    }
}
