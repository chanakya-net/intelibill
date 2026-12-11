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

    private static OperationalRestrictionDeliveryRecord CreateOperationalRestrictionDeliveryRecordForSave(
        SavedSuspension saved,
        SuspensionShop shop,
        EntitlementSnapshotV1 snapshot) =>
        new OperationalRestrictionDeliveryRecord
        {

            RestrictionId = saved.Id,
            AccountId = saved.AccountId,
            ShopId = shop.ShopId,
            ShopName = shop.ShopName,
            EventId = snapshot.EventId,
        };
}
