using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class SuspensionStore
{

    private static OperationalRestrictionReleaseDeliveryRecord CreateOperationalRestrictionReleaseDeliveryRecordForRelease(
        SavedRelease release,
        SavedSuspension saved,
        ReleaseShopImpact shop,
        EntitlementSnapshotV1 snapshot) =>
        new OperationalRestrictionReleaseDeliveryRecord
        {

            ReleaseId = release.Id,
            AccountId = saved.AccountId,
            ShopId = shop.ShopId,
            EventId = snapshot.EventId,
        };
}
