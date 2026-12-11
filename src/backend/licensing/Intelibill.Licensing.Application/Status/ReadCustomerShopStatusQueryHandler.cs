using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The merchant's shop status read through a verified delegation. It is actor-scoped: the merchant proved live
/// shop membership before signing the exact shop path; commercial facts additionally need the actor's own live
/// Owner/Manager billing role in the shop's account, checked here independently of any shop role.
/// </summary>
public sealed class ReadCustomerShopStatusQueryHandler(
    IBillingDelegationAccess access,
    ISubscriptionStatusStore store,
    ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks,
    IEntitlementSynchronizationReader synchronization,
    ISuspensionStore suspensions,
    IClosureStore closures)
{
    public Task<ErrorOr<ShopSubscriptionStatusV1>> Handle(ReadCustomerShopStatusQuery message, CancellationToken ct)
    {
        var (delegation, shop) = message;
        if (delegation.AccountId is not null || delegation.Action != SubscriptionStatusV1.ShopRead || shop == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<ShopSubscriptionStatusV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync<ShopSubscriptionStatusV1>(delegation, async (scope, token) =>
        {
            var at = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            await store.UseShopAsync(shop, token);
            var coverage = await reader.ReadShopAsync(shop, token, at);
            if (coverage is null)
            {
                return SubscriptionStatusProjection.Shop(shop, at, null, commercial: false);
            }

            await scope.UseAccountAsync(coverage.AccountId, token);
            var commercial = await store.HoldsCommercialRoleAsync(coverage.AccountId, scope.ActorId, token);
            var sync = await synchronization.ReadAsync(coverage.AccountId, [shop], token);
            var suspension = await suspensions.ReadCustomerAsync(coverage.AccountId, shop, at, token);
            var closure = await closures.ReadShopClosureStatusAsync(coverage.AccountId, shop, token);
            return SubscriptionStatusProjection.Shop(shop, at, coverage, commercial, sync.GetValueOrDefault(shop)) with
            {
                Suspension = suspension,
                ClosedAt = closure.ClosedAt,
                ReopenedAt = closure.ReopenedAt,
                ReopeningRequiredRevision = closure.ReopeningRevision,
            };
        }, ct);
    }
}
