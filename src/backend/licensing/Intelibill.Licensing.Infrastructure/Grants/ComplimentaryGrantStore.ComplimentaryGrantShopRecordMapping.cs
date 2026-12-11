using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Data;

namespace Intelibill.Licensing.Infrastructure.Grants;

internal sealed partial class ComplimentaryGrantStore
{

    private static ComplimentaryGrantShopRecord CreateComplimentaryGrantShopRecordForSaveCore(
        StoredComplimentaryGrant grant,
        GrantShopSource shop,
        ComplimentaryGrantFacts facts) =>
        new ComplimentaryGrantShopRecord
        {

            GrantId = grant.GrantId,
            AccountId = grant.AccountId,
            TermId = grant.TermId,
            ShopId = shop.ShopId,
            AffiliationRequestId = shop.AffiliationRequestId,
            StartsAt = facts.StartsAt,
            EndsAt = facts.EndsAt,
        };
}
