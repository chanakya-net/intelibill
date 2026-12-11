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

    private static ComplimentaryGrantRecord CreateComplimentaryGrantRecordForSaveCore(
        StoredComplimentaryGrant grant,
        ComplimentaryGrantFacts facts,
        Int64 version) =>
        new ComplimentaryGrantRecord
        {

            GrantId = grant.GrantId,
            AccountId = grant.AccountId,
            TermId = grant.TermId,
            Basis = "Complimentary",
            StartsAt = facts.StartsAt,
            EndsAt = facts.EndsAt,
            CoverageMode = facts.CoverageMode,
            ShopCapacity = facts.ShopIds.Length,
            MemberAllowance = facts.MemberAllowance,
            PolicyVersion = Domain.Policies.ComplimentaryAccessPolicy.Version,
            GrantedVersion = version,
            RecordedAt = grant.RecordedAt,
        };
}
