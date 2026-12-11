using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>Previews a shop's trial eligibility under the current trial policy, in the delegation transaction.</summary>
public sealed class PreviewShopTrialQueryHandler(
    ITrialStore store,
    ITrialPolicyReader policies,
    IBillingDelegationAccess access,
    TrialDeliveryClock clock)
{
    public Task<ErrorOr<ShopTrialPreviewV1>> Handle(PreviewShopTrialQuery message, CancellationToken ct)
    {
        var (proof, shop) = message;
        return access.ExecuteAsync<ShopTrialPreviewV1>(proof, (_, token) => PreviewInScopeAsync(shop, proof.ReplayId, token), ct);
    }

    private async Task<ErrorOr<ShopTrialPreviewV1>> PreviewInScopeAsync(Guid shop, Guid replay, CancellationToken ct)
    {
        var affiliation = await store.UseShopAsync(shop, ct);
        var policy = await policies.ReadAsync(replay, ct);
        if (affiliation is { } bound)
        {
            await store.UseAccountAsync(bound.AccountId, ct);
        }

        var at = SubscriptionStatusProjection.EvaluationInstant(clock.Time);
        var interval = ShopTrialCapacity.Interval(at);
        var reason = TrialEligibilityPolicy.Check(affiliation, await store.HasHistoryAsync(shop, ct),
            await store.HasPaidCoverageAsync(shop, ct), policy);
        if (reason is null)
        {
            reason = await ShopTrialCapacity.ReasonAsync(store, affiliation!, policy!, interval, ct);
        }

        return new ShopTrialPreviewV1(shop, policy, reason is null, reason, at, interval.EndsAt);
    }
}
