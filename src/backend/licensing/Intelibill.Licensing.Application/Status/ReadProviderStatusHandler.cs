using Intelibill.Licensing.Application.Restrictions;
using ErrorOr;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// Provider status reads. A live, MFA-enrolled administrator on a live session needs the persisted Support,
/// Billing or Licensing Manager grant (re-read under lock); commercial facts need Billing or Licensing Manager.
/// Platform Owner and Security Administrator alone grant nothing here. No merchant business data is read.
/// </summary>
public sealed partial class ReadProviderStatusHandler(ISubscriptionStatusStore store, ISubscriptionAccessFactsReader reader,
    TimeProvider statusClock, TimeProvider sessionClock, IEntitlementSynchronizationReader synchronization,
    ScheduleCancellationHandler cancellation, IClosureStore closures)
{
    public Task<ErrorOr<AccountSubscriptionStatusV1>> ReadAccountAsync(AdminSessionCaller caller, Guid account, Guid? after,
        CancellationToken ct) => store.InProviderTransactionAsync<AccountSubscriptionStatusV1>(async token =>
    {
        if (account == Guid.Empty || after == Guid.Empty) return SubscriptionStatusErrors.ShopNotCovered;
        var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
        if (grant.IsError) return grant.Errors;
        await store.UseAccountAsync(account, token);
        var rows = await reader.ReadAccountAsync(account, after, SubscriptionStatusV1.PageSize + 1, token);
        var sync = await synchronization.ReadPageAsync(account, rows, token);
        var enforced = sync.Values.Any(item => item.EnforcementActivatedAt is not null)
            || await synchronization.HasEnforcedShopAsync(account, token);
        return SubscriptionStatusProjection.Account(account, SubscriptionStatusProjection.EvaluationInstant(statusClock),
            rows, grant.Value, sync, enforced);
    }, ct);

    public Task<ErrorOr<ShopSubscriptionStatusV1>> ReadShopAsync(AdminSessionCaller caller, Guid account, Guid shop,
        CancellationToken ct) => store.InProviderTransactionAsync<ShopSubscriptionStatusV1>(async token =>
    {
        if (account == Guid.Empty || shop == Guid.Empty) return SubscriptionStatusErrors.ShopNotCovered;
        var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
        if (grant.IsError) return grant.Errors;
        await store.UseAccountAsync(account, token);
        var coverage = await reader.ReadShopAsync(shop, token);
        if (coverage is null || coverage.AccountId != account) return SubscriptionStatusErrors.ShopNotCovered;
        var sync = await synchronization.ReadAsync(account, [shop], token);
        return SubscriptionStatusProjection.Shop(shop, SubscriptionStatusProjection.EvaluationInstant(statusClock),
            coverage, grant.Value, sync.GetValueOrDefault(shop));
    }, ct);

    public Task<ErrorOr<SubscriptionCancellationDetailV1>> ReadCancellationAsync(AdminSessionCaller caller, Guid account,
        Guid term, Guid? after, CancellationToken ct) => store.InProviderTransactionAsync<SubscriptionCancellationDetailV1>(async token =>
    {
        var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
        if (grant.IsError) return grant.Errors;
        await store.UseAccountAsync(account, token);
        return await cancellation.ReadDetailAsync(account, term, after, grant.Value, savedOnly: true, token);
    }, ct);
}
