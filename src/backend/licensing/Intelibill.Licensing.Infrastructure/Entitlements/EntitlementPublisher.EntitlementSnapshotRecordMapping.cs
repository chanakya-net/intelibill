using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class EntitlementPublisher
{

    private static EntitlementSnapshotRecord CreateEntitlementSnapshotRecordForAppend(
        EntitlementSnapshotV1 snapshot) =>
        new EntitlementSnapshotRecord
        {

            EventId = snapshot.EventId,
            AccountId = snapshot.AccountId,
            ShopId = snapshot.ShopId,
            AffiliationRequestId = snapshot.AffiliationRequestId,
            AccountRevision = snapshot.Account!.Revision,
            ShopRevision = snapshot.Shop!.Revision,
            ClosureRevision = snapshot.Shop.ClosureRevision,
            PublisherProtocol = 2,
        };
}
