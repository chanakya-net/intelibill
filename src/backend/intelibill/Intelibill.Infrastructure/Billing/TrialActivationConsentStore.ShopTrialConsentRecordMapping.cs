using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Billing;
using Intelibill.Domain.Enums;
using static Intelibill.Infrastructure.Billing.ShopAffiliationConsentStore;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Text.Json;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class TrialActivationConsentStore
{

    private static ShopTrialConsentRecord CreateShopTrialConsentRecordForRecord(
        ShopTrialConsentV1 consent,
        Guid shop,
        LiveOwner owner,
        ShopTrialAcceptanceV1 accepted,
        DateTimeOffset at,
        Int32 members) =>
        new ShopTrialConsentRecord
        {

            EventId = consent.EventId,
            ShopId = shop,
            ActorId = owner.ActorId,
            MembershipId = owner.MembershipId,
            AuthorityVersion = owner.Version,
            OperationKey = accepted.OperationKey,
            AcceptedAt = at,
            ActiveMembers = members,
            Payload = JsonSerializer.Serialize(consent, Json),
        };
}
