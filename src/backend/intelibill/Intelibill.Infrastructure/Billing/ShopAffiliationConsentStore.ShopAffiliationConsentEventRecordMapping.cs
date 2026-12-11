using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class ShopAffiliationConsentStore
{

    private static ShopAffiliationConsentEventRecord CreateShopAffiliationConsentEventRecordForRecord(
        ShopAffiliationRequestV1 request,
        LiveOwner owner,
        Guid operation,
        String kind,
        DateTimeOffset now) =>
        new ShopAffiliationConsentEventRecord
        {

            Id = Guid.NewGuid(),
            ShopId = request.ShopId,
            AccountId = request.AccountId,
            RequestId = request.RequestId,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = operation,
            Kind = kind,
            RecordedAt = now,
            TermId = request.Term?.TermId,
            ShopName = owner.ShopName,
            OwnerName = owner.OwnerName,
            RequestExpiresAt = request.ExpiresAt,
        };
}
