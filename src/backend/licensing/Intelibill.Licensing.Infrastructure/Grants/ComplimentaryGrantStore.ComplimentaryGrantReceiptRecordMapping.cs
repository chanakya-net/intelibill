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

    private static ComplimentaryGrantReceiptRecord CreateComplimentaryGrantReceiptRecordForSaveCore(
        StoredComplimentaryGrant grant,
        ComplimentaryGrantFacts facts) =>
        new ComplimentaryGrantReceiptRecord
        {

            GrantId = grant.GrantId,
            AccountId = grant.AccountId,
            OperationKey = grant.OperationKey,
            AdminId = grant.AdminId,
            SessionId = grant.SessionId,
            Reason = facts.Reason,
            PayloadDigest = grant.PayloadDigest,
            SourceHash = grant.SourceHash,
            ExpectedVersion = grant.ExpectedVersion,
            RecordedAt = grant.RecordedAt,
            PaymentOrderId = facts.PaymentOrderId,
        };
}
