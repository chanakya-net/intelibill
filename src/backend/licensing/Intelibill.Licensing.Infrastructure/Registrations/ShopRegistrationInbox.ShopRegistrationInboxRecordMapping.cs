using Intelibill.Licensing.Application.Registrations;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Registrations;

public sealed partial class ShopRegistrationInbox
{

    private static ShopRegistrationInboxRecord CreateShopRegistrationInboxRecordForReceive(
        ShopRegistrationV1 shop,
        String digest) =>
        new ShopRegistrationInboxRecord
        {

            EventId = shop.EventId,
            ShopId = shop.ShopId,
            Revision = shop.Revision,
            Digest = digest,
        };
}
