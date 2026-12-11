using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementExceptionStore
{

    private IQueryable<ExceptionDetailRow> AdminDetailRows(Guid account, Guid exceptionId, DateTimeOffset now) =>
        (
        from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
        .AsNoTracking()
        where ((e.AccountId == account)
            && (e.ExceptionId == exceptionId))
        select new ExceptionDetailRow(
            e.ExceptionId,
            e.AccountId,
            e.TermId,
            (long)e.ProposalRevision,
            e.TermsDigest,
            e.OutgoingShopId,
            e.OutgoingShopName,
            e.OutgoingAffiliationId,
            e.IncomingShopId,
            e.IncomingShopName,
            e.IncomingAffiliationId,
            (int)e.Capacity,
            (int)e.MemberAllowance,
            e.NormalRenewalAt,
            e.RequestedEarlyStartAt,
            e.PaidCutoverAt,
            e.OverlapDisposition,
            (DateTimeOffset?)e.ObservedPermitDeadline,
            e.ObservedAt,
            (DateTimeOffset?)e.LastContactAt,
            (DateTimeOffset?)e.LastSynchronizedAt,
            (int)e.ObservedPermitCount,
            e.RequestReason,
            e.ExpiresAt,
            e.RequesterId,
            (int)e.RequesterRevision,
            e.State,
            e.Reason,
            (Guid?)e.OutgoingConsentEvent,
            (Guid?)e.OutgoingRevokeEvent,
            (Guid?)e.OutgoingActorId,
            (long?)e.OutgoingAuthorityVersion,
            (int?)e.OutgoingActiveMembers,
            e.OutgoingSeatHash,
            (DateTimeOffset?)e.OutgoingConsentedAt,
            (Guid?)e.IncomingConsentEvent,
            (Guid?)e.IncomingRevokeEvent,
            (Guid?)e.IncomingActorId,
            (long?)e.IncomingAuthorityVersion,
            (int?)e.IncomingActiveMembers,
            e.IncomingSeatHash,
            (DateTimeOffset?)e.IncomingConsentedAt,
            (LicensingDbContext.CoverageExceptionOwnerCurrentValue(e.AccountId, e.ExceptionId) == true),
            (LicensingDbContext.CoverageExceptionStaleValue(e.ExceptionId, now) == true)));
}
