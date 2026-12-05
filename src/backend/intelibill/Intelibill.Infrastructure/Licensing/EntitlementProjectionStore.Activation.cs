using Intelibill.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Infrastructure.Licensing;

public sealed partial class EntitlementProjectionStore
{
    private bool IsEnforcementEnabled => enforcementOptions?.CurrentValue.EnforcementEnabled == true;

    private DateTimeOffset? ResolveEnforcementActivatedAt(ApplyPlan plan, DateTimeOffset appliedAt)
    {
        if (plan.Reason is not null)
            return null;
        if (plan.Shop?.EnforcementActivatedAt is { } existing)
            return existing;
        return IsEnforcementEnabled ? appliedAt : null;
    }

    private bool ApplyShopProjection(
        EntitlementSnapshotV1 snapshot,
        ApplyPlan plan,
        bool nextShop,
        DateTimeOffset appliedAt)
    {
        if (nextShop)
        {
            if (plan.Transferring)
            {
                db.Entry(plan.Shop!).Property(s => s.AccountId).CurrentValue = snapshot.AccountId;
                db.Entry(plan.Shop!).Property(s => s.AffiliationRequestId).CurrentValue = snapshot.AffiliationRequestId;
            }

            var shop = UpdateShop(snapshot, plan.Shop);
            return ActivateIfEnabled(shop, appliedAt);
        }

        if (plan.Reason is null && plan.Shop is not null)
            return ActivateIfEnabled(plan.Shop, appliedAt);

        return false;
    }

    private bool ActivateIfEnabled(ShopLicenseState shop, DateTimeOffset appliedAt)
    {
        if (!IsEnforcementEnabled || shop.EnforcementActivatedAt is not null)
            return false;

        var activated = shop.ActivateEnforcement(appliedAt);
        return !activated.IsError;
    }
}
