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

    private static SubscriptionCoverageTermRecord CreateSubscriptionCoverageTermRecordForSaveCore(
        StoredComplimentaryGrant grant,
        ComplimentaryGrantFacts facts) =>
        new SubscriptionCoverageTermRecord
        {

            TermId = grant.TermId,
            AccountId = grant.AccountId,
            Mode = facts.CoverageMode,
            Capacity = facts.ShopIds.Length,
            StartsAt = facts.StartsAt,
            EndsAt = facts.EndsAt,
        };
}
