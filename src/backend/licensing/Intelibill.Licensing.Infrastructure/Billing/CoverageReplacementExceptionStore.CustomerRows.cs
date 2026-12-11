using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementExceptionStore
{

    private IQueryable<CoverageReplacementExceptionV1> CustomerRows(Guid account, DateTimeOffset now) =>
        (
        from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
        .AsNoTracking()
        from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaidSlotHandoffRecord>()
        .AsNoTracking()
        .Where(h => ((h.ExceptionId == e.ExceptionId)
            && (h.AccountId == e.AccountId))).DefaultIfEmpty()
        where (e.AccountId == account)
        select new CoverageReplacementExceptionV1(
            ExceptionId: default!,
            AccountId: default!,
            TermId: default!,
            ProposalRevision: default!,
            TermsDigest: default!,
            OutgoingShopId: default!,
            OutgoingShopName: default!,
            OutgoingAffiliationId: default!,
            IncomingShopId: default!,
            IncomingShopName: default!,
            IncomingAffiliationId: default!,
            Capacity: default!,
            MemberAllowance: default!,
            NormalRenewalAt: default!,
            RequestedEarlyStartAt: default!,
            PaidCutoverAt: default!,
            OverlapDisposition: default!,
            ObservedPermitDeadline: default!,
            ObservedAt: default!,
            LastContactAt: default!,
            LastSynchronizedAt: default!,
            ObservedPermitCount: default!,
            DisconnectedQueuesUnknown: default!,
            RequestReason: default!,
            CreatedAt: default!,
            ExpiresAt: default!,
            State: default!,
            Reason: default!,
            OutgoingConsentState: default!,
            IncomingConsentState: default!,
            CourtesyGrantId: default!,
            CourtesyStartsAt: default!,
            CourtesyEndsAt: default!,
            OutgoingActivation: default!,
            IncomingActivation: default!,
            CourtesyActivation: default!,
            ApprovedAt: default!,
            AppliedAt: default!)
        {

            ExceptionId = e.ExceptionId,
            AccountId = e.AccountId,
            TermId = e.TermId,
            ProposalRevision = (long)e.ProposalRevision,
            TermsDigest = e.TermsDigest,
            OutgoingShopId = e.OutgoingShopId,
            OutgoingShopName = e.OutgoingShopName,
            OutgoingAffiliationId = e.OutgoingAffiliationId,
            IncomingShopId = e.IncomingShopId,
            IncomingShopName = e.IncomingShopName,
            IncomingAffiliationId = e.IncomingAffiliationId,
            Capacity = (int)e.Capacity,
            MemberAllowance = (int)e.MemberAllowance,
            NormalRenewalAt = e.NormalRenewalAt,
            RequestedEarlyStartAt = e.RequestedEarlyStartAt,
            PaidCutoverAt = e.PaidCutoverAt,
            OverlapDisposition = e.OverlapDisposition,
            ObservedPermitDeadline = (DateTimeOffset?)e.ObservedPermitDeadline,
            ObservedAt = e.ObservedAt,
            LastContactAt = (DateTimeOffset?)e.LastContactAt,
            LastSynchronizedAt = (DateTimeOffset?)e.LastSynchronizedAt,
            ObservedPermitCount = (int)e.ObservedPermitCount,
            DisconnectedQueuesUnknown = true,
            RequestReason = e.RequestReason,
            CreatedAt = e.CreatedAt,
            ExpiresAt = e.ExpiresAt,
            State = ((LicensingDbContext.CoverageExceptionStaleValue(e.ExceptionId, now) == true) ? "Blocked" : e.State),
            Reason = e.Reason,
            OutgoingConsentState = ((e.OutgoingRevokeEvent != null) ? "Revoked" : (e
                .OutgoingConsentEvent != null) ? "Accepted" : "AwaitingConsent"),
            IncomingConsentState = ((e.IncomingRevokeEvent != null) ? "Revoked" : (e
                .IncomingConsentEvent != null) ? "Accepted" : "AwaitingConsent"),
            CourtesyGrantId = (Guid?)h.CourtesyGrantId,
            CourtesyStartsAt = (DateTimeOffset?)h.CourtesyStartsAt,
            CourtesyEndsAt = (DateTimeOffset?)((h.CourtesyGrantId != null) ? h.CutoverAt : null),
            OutgoingActivation = LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "Outgoing", now)!,
            IncomingActivation = LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingPaid", now)!,
            CourtesyActivation = LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingCourtesy", now)!,
            ApprovedAt = (DateTimeOffset?)e.ApprovedAt,
            AppliedAt = (DateTimeOffset?)e.AppliedAt

        }

    );

}
