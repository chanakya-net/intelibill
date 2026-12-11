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

#pragma warning disable CA1506 // Keep the existing scoped dependencies and transaction boundary.
internal sealed partial class CoverageReplacementExceptionStore
#pragma warning restore CA1506
{
    public async Task<ErrorOr<T>> InAdminTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var result = await operation(ct);
            if (!result.IsError)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected)
        {
            return Errors.Coverage.ExceptionBusy;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.UniqueViolation)
        {
            return Errors.Coverage.ExceptionChanged;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, SqlState(error) ?? error.GetType().Name);
            return Errors.Coverage.ExceptionUnavailable;
        }
    }

    public async Task<(AdminIdentity? Actor, AdminSession? Session)> LockProviderAsync(AdminSessionCaller caller, CancellationToken ct)
    {
        var actors = await db.Set<AdminIdentity>().Where(row => row.Id == caller.AdminId).ForShare().AsNoTracking().ToListAsync(ct);
        var session = await AdminAuthorityLocks.LockSessionAsync(db, caller, ct);
        return (actors.SingleOrDefault(), session);
    }

    public Task EnterAdminAsync(
        Guid adminId,
        Guid sessionId,
        Guid account,
        CancellationToken ct) =>
        db.SetLocalConfigsAsync(
            [
            (LicensingSessionSetting.ExceptionAdminId, adminId.ToString("D")),
            (LicensingSessionSetting.ExceptionSessionId, sessionId.ToString("D")),
            (LicensingSessionSetting.GrantAdminId, adminId.ToString("D")),
            (LicensingSessionSetting.BillingAccountId, account.ToString("D"))],
            ct);

    public Task LockAccountAsync(Guid account, CancellationToken ct) => BillingAccountLock.TakeAsync(db, account, ct);

    public async Task<AdminCoverageExceptionListV1> ListAdminAsync(Guid account, DateTimeOffset now, CancellationToken ct)
    {
        var items = await (
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
            .AsNoTracking()
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaidSlotHandoffRecord>()
            .AsNoTracking()
            .Where(h => ((h.ExceptionId == e.ExceptionId)
                && (h.AccountId == e.AccountId))).DefaultIfEmpty()
            where (e.AccountId == account)
            orderby e.CreatedAt descending, e.ExceptionId
            select new AdminCoverageExceptionSummaryV1(
                e.ExceptionId,
                e.AccountId,
                e.TermId,
                (long)e.ProposalRevision,
                e.OutgoingShopId,
                e.OutgoingShopName,
                e.IncomingShopId,
                e.IncomingShopName,
                e.NormalRenewalAt,
                e.RequestedEarlyStartAt,
                e.PaidCutoverAt,
                e.OverlapDisposition,
                (DateTimeOffset?)e.ObservedPermitDeadline,
                ((LicensingDbContext.CoverageExceptionStaleValue(e.ExceptionId, now) == true) ? "Blocked" : e.State),
                ((e.OutgoingRevokeEvent != null) ? "Revoked" : (e.OutgoingConsentEvent != null) ? "Accepted" : "AwaitingConsent"),
                ((e.IncomingRevokeEvent != null) ? "Revoked" : (e.IncomingConsentEvent != null) ? "Accepted" : "AwaitingConsent"),
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "Outgoing", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingPaid", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingCourtesy", now)!,
                (Guid?)h.CourtesyGrantId,
                e.CreatedAt))
            .Take(CoverageReplacementExceptionsV1.PageSize)
            .ToArrayAsync(ct);
        return new(account, now, items);
    }

    public async Task<ErrorOr<AdminCoverageExceptionPreviewV1>> PreviewAdminAsync(
        Guid account,
        Guid exceptionId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var row = await AdminDetailRows(account, exceptionId, now)
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return Errors.Coverage.ExceptionNotFound;
        }

        var live = await ReadAdminLiveContextAsync(account, row, now, ct);
        var approval = await ReadLatestApprovalAsync(account, exceptionId, now, ct);
        var blocking = CollectBlockingReasons(row, live, approval, now);
        var sourceHash = BuildAdminSourceHash(row, live);
        var courtesyStart = row.RequestedEarlyStartAt > now ? row.RequestedEarlyStartAt : now;
        var courtesy = row.OverlapDisposition == CoverageReplacementExceptionsV1.CourtesyBridgeDisposition
                && courtesyStart < row.PaidCutoverAt;
        var outStatus = ConsentLabel(row.OutgoingConsentEvent, row.OutgoingRevokeEvent);
        var inStatus = ConsentLabel(row.IncomingConsentEvent, row.IncomingRevokeEvent);
        return new AdminCoverageExceptionPreviewV1(
                row.ExceptionId,
                row.AccountId,
                row.TermId,
                row.ProposalRevision,
                sourceHash,
                row.TermsDigest,
                live.GrantScopeVersion,
                row.OutgoingShopId,
                row.OutgoingShopName,
                row.OutgoingAffiliationId,
                row.IncomingShopId,
                row.IncomingShopName,
                row.IncomingAffiliationId,
                row.Capacity,
                row.MemberAllowance,
                row.NormalRenewalAt,
                row.RequestedEarlyStartAt,
                row.PaidCutoverAt,
                row.OverlapDisposition,
                live.LivePermitDeadline ?? row.ObservedPermitDeadline,
                now,
                live.LastContactAt ?? row.LastContactAt,
                live.LastSynchronizedAt ?? row.LastSynchronizedAt,
                live.OutstandingPermitCount,
                true,
                CoverageReplacementExceptionsV1.DisconnectedQueuesNotice,
                row.RequesterId,
                row.RequesterRevision,
                row.OwnerCurrent,
                true,
                OutgoingConsent(row, outStatus),
                IncomingConsent(row, inStatus),
                row.RequestReason,
                row.IsStale ? "Blocked" : row.State,
                row.Reason,
                blocking.Length == 0
                && row.State == "ReadyForReview"
                && !row.IsStale,
                blocking,
                courtesy,
                courtesy ? courtesyStart : null,
                courtesy ? row.PaidCutoverAt : null,
                approval);
    }

    private static AdminCoverageExceptionConsentV1 OutgoingConsent(ExceptionDetailRow row, string status) =>
        new(
            CoverageReplacementExceptionsV1.OutgoingLeg,
            row.OutgoingShopId,
            row.OutgoingShopName,
            status,
            row.OutgoingConsentEvent,
            row.OutgoingActorId,
            row.OutgoingAuthorityVersion,
            row.OutgoingActiveMembers,
            row.OutgoingConsentedAt);

    private static AdminCoverageExceptionConsentV1 IncomingConsent(ExceptionDetailRow row, string status) =>
        new(
            CoverageReplacementExceptionsV1.IncomingLeg,
            row.IncomingShopId,
            row.IncomingShopName,
            status,
            row.IncomingConsentEvent,
            row.IncomingActorId,
            row.IncomingAuthorityVersion,
            row.IncomingActiveMembers,
            row.IncomingConsentedAt);

    public async Task<ErrorOr<AdminCoverageExceptionApprovalV1>> RecordApprovalAndQueuePrepareAsync(
        (Guid Account, Guid ExceptionId) identity,
        (AdminSessionCaller Caller, DateTimeOffset MfaVerifiedAt, DateTimeOffset AuthorizedAt, DateTimeOffset DecidedAt) authority,
        (ApproveCoverageReplacementRequestV1 Request, string NormalizedReason, string PayloadDigest) submission,
        AdminCoverageExceptionPreviewV1 preview,
        CancellationToken ct)
    {
        var (account, exceptionId) = identity;
        var (caller, mfaVerifiedAt, authorizedAt, decidedAt) = authority;
        var (request, normalizedReason, payloadDigest) = submission;
        var generation = await db.SelectScalar(
                () => (((
            from persistedRow217 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionApprovalRecord>()
            .AsNoTracking()
            where ((persistedRow217.AccountId == account)
                && (persistedRow217.ExceptionId == exceptionId))
            select (long?)persistedRow217.Generation).Max() ?? 0) + 1))
            .SingleAsync(ct);
        var approvalId = Guid.NewGuid();
        var prepareEventId = Guid.NewGuid();
        var expiresAt = decidedAt.AddMinutes(15);
        if (preview.PaidCutoverAt < expiresAt)
        {
            expiresAt = preview.PaidCutoverAt;
        }

        if (preview.NormalRenewalAt < expiresAt)
        {
            expiresAt = preview.NormalRenewalAt;
        }

        var prepare = CreatePrepareCommand(identity, approvalId, generation, prepareEventId, preview, expiresAt);
        var payload = JsonSerializer.SerializeToUtf8Bytes(prepare, EntitlementSnapshotsV1.Json);
        await new LeasedHttpOutbox(db).AppendAsync(
                prepareEventId,
                account,
                preview.OutgoingShopId,
                CoverageReplacementExceptionsV1.PrepareKind,
                payload,
                SignedServiceAssertion.Digest(payload),
                EntitlementSnapshotsV1.Instant(deliveryClock),
                ct);
        {
            var statementRow = CreateApprovalRecord(
                    (approvalId, exceptionId, account),
                    (preview, generation),
                    (caller, mfaVerifiedAt, authorizedAt, decidedAt),
                    (request, payloadDigest, normalizedReason),
                    (prepareEventId, expiresAt));
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        var updated = await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.ExceptionId == exceptionId)
                && persistedRow.State == "ReadyForReview"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Preparing")
            .SetProperty(persistedRow => persistedRow.ApprovedAt, decidedAt),
                ct);
        if (updated != 1)
        {
            return Errors.Coverage.ExceptionChanged;
        }

        return (await FindApprovalByKeyAsync(account, request.OperationKey, decidedAt, ct))!.View;
    }

    private static CoverageExceptionCommandV1 CreatePrepareCommand(
        (Guid Account, Guid ExceptionId) identity,
        Guid approvalId,
        long generation,
        Guid prepareEventId,
        AdminCoverageExceptionPreviewV1 preview,
        DateTimeOffset expiresAt)
    {
        var (account, exceptionId) = identity;
        return new CoverageExceptionCommandV1(
            CoverageReplacementExceptionsV1.SchemaVersion,
            prepareEventId,
            CoverageReplacementExceptionsV1.PrepareKind,
            exceptionId,
            approvalId,
            generation,
            account,
            preview.TermId,
            preview.OutgoingShopId,
            preview.OutgoingAffiliationId,
            preview.IncomingShopId,
            preview.IncomingAffiliationId,
            preview.ProposalRevision,
            preview.TermsDigest,
            preview.RequestedEarlyStartAt,
            preview.PaidCutoverAt,
            preview.NormalRenewalAt,
            preview.OverlapDisposition,
            preview.MemberAllowance,
            preview.OutgoingConsent.EventId!.Value,
            preview.IncomingConsent.EventId!.Value,
            preview.ObservedPermitDeadline,
            expiresAt);
    }

    private static string[] CollectBlockingReasons(ExceptionDetailRow row, AdminLiveContext live,
        AdminCoverageExceptionApprovalV1? approval, DateTimeOffset now)
    {
        var reasons = new List<string>();
        if (!row.OwnerCurrent)
        {
            reasons.Add("BillingOwnerChanged");
        }

        if (row.OutgoingRevokeEvent is not null)
        {
            reasons.Add("OutgoingConsentRevoked");
        }
        else if (row.OutgoingConsentEvent is null)
        {
            reasons.Add("OutgoingConsentMissing");
        }

        if (row.IncomingRevokeEvent is not null)
        {
            reasons.Add("IncomingConsentRevoked");
        }
        else if (row.IncomingConsentEvent is null)
        {
            reasons.Add("IncomingConsentMissing");
        }

        if (row.IncomingActiveMembers > row.MemberAllowance)
        {
            reasons.Add("MemberCapacityExceeded");
        }

        if (now >= row.PaidCutoverAt)
        {
            reasons.Add("PaidCutoverElapsed");
        }

        if (now >= row.ExpiresAt || now >= row.NormalRenewalAt)
        {
            reasons.Add("ProposalExpired");
        }

        if (live.Source is null || ScheduledChangeValidator.ValidateSource(
            live.Source,
            now,
            row.Capacity,
            row.MemberAllowance,
            row.NormalRenewalAt) is not null)
        {
            reasons.Add("TermUnavailable");
        }

        if (live.AnySuspended)
        {
            reasons.Add("ShopSuspended");
        }

        if (live.LivePermitDeadline is { } seen
            && (seen > row.PaidCutoverAt || row.ObservedPermitDeadline is null || seen > row.ObservedPermitDeadline))
        {
            reasons.Add("PermitEvidenceChanged");
        }

        if (row.IsStale)
        {
            reasons.Add("ProposalStale");
        }

        if (approval is { State: "Preparing" or "Consuming" or "Applied" or "Aborting" })
        {
            reasons.Add("ApprovalAlreadyRecorded");
        }

        return [.. reasons];
    }

    private static string BuildAdminSourceHash(ExceptionDetailRow r, AdminLiveContext live) =>
        CheckoutOrdersV1.Digest("coverage-exception-admin-source/1", new
        {
            termSource = live.Source?.Hash() ?? "missing",
            r.TermsDigest,
            r.ProposalRevision,
            r.RequesterId,
            r.RequesterRevision,
            r.OwnerCurrent,
            live.GrantScopeVersion,
            live.AccountRev,
            live.OutRev,
            live.InRev,
            live.LivePermitDeadline,
            live.OutstandingPermitCount,
            r.OutgoingConsentEvent,
            r.OutgoingRevokeEvent,
            r.OutgoingAuthorityVersion,
            r.OutgoingSeatHash,
            r.IncomingConsentEvent,
            r.IncomingRevokeEvent,
            r.IncomingAuthorityVersion,
            r.IncomingSeatHash,
            r.IncomingActiveMembers,
            r.RequestedEarlyStartAt,
            r.PaidCutoverAt,
            r.NormalRenewalAt,
            r.OverlapDisposition,
        });

    private static string ConsentLabel(Guid? accepted, Guid? revoked) =>
        revoked is not null ? "Revoked" : accepted is not null ? "Accepted" : "AwaitingConsent";

    private static string? SqlState(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Coverage replacement exception storage unavailable ({Cause}).")]
    private static partial void LogUnavailable(ILogger logger, string cause);

    private sealed record HeadRevisions(long AccountRev, long OutRev, long InRev);

    private sealed record AdminLiveContext(
        CapacityChangeSource? Source, long GrantScopeVersion, long AccountRev, long OutRev, long InRev,
        DateTimeOffset? LivePermitDeadline, DateTimeOffset? LastContactAt, DateTimeOffset? LastSynchronizedAt,
        int OutstandingPermitCount, bool AnySuspended);

    private sealed record ExceptionDetailRow(
        Guid ExceptionId, Guid AccountId, Guid TermId, long ProposalRevision, string TermsDigest,
        Guid OutgoingShopId, string OutgoingShopName, Guid OutgoingAffiliationId,
        Guid IncomingShopId, string IncomingShopName, Guid IncomingAffiliationId,
        int Capacity, int MemberAllowance,
        DateTimeOffset NormalRenewalAt, DateTimeOffset RequestedEarlyStartAt, DateTimeOffset PaidCutoverAt,
        string OverlapDisposition, DateTimeOffset? ObservedPermitDeadline, DateTimeOffset ObservedAt,
        DateTimeOffset? LastContactAt, DateTimeOffset? LastSynchronizedAt, int ObservedPermitCount,
        string RequestReason, DateTimeOffset ExpiresAt, Guid RequesterId, int RequesterRevision,
        string State, string? Reason,
        Guid? OutgoingConsentEvent, Guid? OutgoingRevokeEvent, Guid? OutgoingActorId, long? OutgoingAuthorityVersion,
        int? OutgoingActiveMembers, string? OutgoingSeatHash, DateTimeOffset? OutgoingConsentedAt,
        Guid? IncomingConsentEvent, Guid? IncomingRevokeEvent, Guid? IncomingActorId, long? IncomingAuthorityVersion,
        int? IncomingActiveMembers, string? IncomingSeatHash, DateTimeOffset? IncomingConsentedAt,
        bool OwnerCurrent, bool IsStale);

    private sealed record ApprovalRow(
        Guid ApprovalId, Guid ExceptionId, Guid AccountId, Guid TermId, long Generation, Guid OperationKey,
        Guid AdminId, string PayloadDigest, string Disposition, string Reason, DateTimeOffset DecidedAt,
        string State, string? OutcomeReason, int? MerchantPermitCount, DateTimeOffset? MerchantMaxPermitEnd,
        Guid? CourtesyGrantId, Guid? CourtesyTermId, DateTimeOffset? CourtesyStartsAt, DateTimeOffset? CourtesyEndsAt,
        DateTimeOffset PaidCutoverAt, DateTimeOffset NormalRenewalAt, DateTimeOffset? AppliedAt,
        string OutgoingActivation, string IncomingActivation, string CourtesyActivation)
    {
        internal AdminCoverageExceptionApprovalV1 ToView() => new(
            ApprovalId, ExceptionId, AccountId, TermId, Generation, OperationKey, AdminId, Disposition, Reason,
            DecidedAt, State, OutcomeReason, MerchantPermitCount, MerchantMaxPermitEnd, CourtesyGrantId, CourtesyTermId,
            CourtesyStartsAt, CourtesyEndsAt, PaidCutoverAt, NormalRenewalAt,
            OutgoingActivation, IncomingActivation, CourtesyActivation, AppliedAt);
    }
}
