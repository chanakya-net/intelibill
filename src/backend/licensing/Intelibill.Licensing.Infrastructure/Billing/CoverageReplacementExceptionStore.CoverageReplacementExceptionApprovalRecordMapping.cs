using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Data;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementExceptionStore
{

    private static CoverageReplacementExceptionApprovalRecord CreateCoverageReplacementExceptionApprovalRecordForRecordApprovalAndQueuePrepare(
        Guid approvalId,
        Guid exceptionId,
        Guid account,
        AdminCoverageExceptionPreviewV1 preview,
        Int64 generation,
        AdminSessionCaller caller,
        DateTimeOffset mfaVerifiedAt,
        DateTimeOffset authorizedAt,
        DateTimeOffset decidedAt,
        ApproveCoverageReplacementRequestV1 request,
        String payloadDigest,
        String normalizedReason,
        Guid prepareEventId,
        DateTimeOffset expiresAt) =>
        new CoverageReplacementExceptionApprovalRecord
        {

            ApprovalId = approvalId,
            ExceptionId = exceptionId,
            AccountId = account,
            TermId = preview.TermId,
            Generation = generation,
            AdminId = caller.AdminId,
            SessionId = caller.SessionId,
            MfaVerifiedAt = mfaVerifiedAt,
            AuthorizedAt = authorizedAt,
            DecidedAt = decidedAt,
            OperationKey = request.OperationKey,
            PayloadDigest = payloadDigest,
            ExpectedProposalRevision = request.ExpectedProposalRevision,
            ExpectedSourceHash = request.ExpectedSourceHash,
            ExpectedTermsDigest = request.ExpectedTermsDigest,
            ExpectedGrantVersion = request.ExpectedGrantVersion,
            Disposition = request.Disposition,
            Reason = normalizedReason,
            PrepareEvent = prepareEventId,
            PrepareExpiresAt = expiresAt,
            State = "Preparing",
        };
}
