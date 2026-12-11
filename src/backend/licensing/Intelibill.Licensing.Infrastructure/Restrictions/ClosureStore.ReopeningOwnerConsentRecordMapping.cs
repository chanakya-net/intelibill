using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{

    private static ReopeningOwnerConsentRecord CreateReopeningOwnerConsentRecordForSaveOwnerConsent(
        Guid account,
        ReopeningTarget target,
        (Guid Actor, String Name) signatory,
        Guid operation,
        DateTimeOffset now,
        ReopeningAuthorityV1 owner)
    {
        var (actor, name) = signatory;
        return new ReopeningOwnerConsentRecord
        {

            AccountId = account,
            ClosureId = target.ClosureId,
            ShopId = target.ShopId,
            AffiliationId = target.AffiliationRequestId,
            ActorId = actor,
            DisplayName = name,
            OperationKey = operation,
            ConsentedAt = now,
            MembershipId = owner.MembershipId,
            OwnerVersion = owner.Version,
        };
    }
}
