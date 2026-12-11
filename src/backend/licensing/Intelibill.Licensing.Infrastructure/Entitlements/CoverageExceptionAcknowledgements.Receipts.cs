using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class CoverageExceptionAcknowledgements
{

    private Task<ApprovalContext?> ReadApprovalAsync(CoverageExceptionReceiptV1 ack, CancellationToken ct)
    {
        return (
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionApprovalRecord>()
            .AsNoTracking()
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
            .AsNoTracking()
            .Where(e => (a.ExceptionId == e.ExceptionId)
                && (a.AccountId == e.AccountId))
            from m in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementMessageRecord>()
            .AsNoTracking()
            .Where(m => ((m.AccountId == a.AccountId)
                && (m.EventId == ack.EventId)))
            where ((((((((a.AccountId == ack.AccountId)
                && (a.ExceptionId == ack.ExceptionId))
                && (a.ApprovalId == ack.ApprovalId))
                && (a.TermId == ack.TermId))
                && (a.Generation == ack.Generation))
                && (m.Kind == ack.Phase))
                && (m.ShopId == ack.RoutingShopId))
                && ((((a.PrepareEvent == ack.EventId)
                || (a.ConsumeEvent != null
                && a.ConsumeEvent == ack.EventId))
                || (a.AbortEvent != null
                && a.AbortEvent == ack.EventId))))
            select new ApprovalContext(
                a.ApprovalId,
                a.ExceptionId,
                a.AccountId,
                a.TermId,
                (long)a.Generation,
                a.AdminId,
                a.SessionId,
                a.OperationKey,
                a.PayloadDigest,
                a.ExpectedSourceHash,
                (long)a.ExpectedGrantVersion,
                a.Disposition,
                a.Reason,
                a.PrepareExpiresAt,
                a.State,
                e.OutgoingShopId,
                e.OutgoingShopName,
                e.OutgoingAffiliationId,
                e.IncomingShopId,
                e.IncomingShopName,
                e.IncomingAffiliationId,
                (int)e.MemberAllowance,
                e.RequestedEarlyStartAt,
                e.PaidCutoverAt,
                e.NormalRenewalAt,
                (DateTimeOffset?)e.ObservedPermitDeadline,
                e.ExpiresAt,
                e.SourceHash,
                e.State,
                (Guid?)e.OutgoingRevokeEvent,
                (Guid?)e.IncomingRevokeEvent,
                m.Payload,
                m.Digest))
            .SingleOrDefaultAsync(ct);
    }

    internal async Task<bool> ApplyReceiptAsync(CoverageExceptionReceiptV1 ack, CancellationToken ct)
    {
        var row = await ReadApprovalAsync(ack, ct);
        if (row is null
                || row.Digest != ack.CommandDigest)
        {
            return false;
        }

        var command = JsonSerializer.Deserialize<CoverageExceptionCommandV1>(row.Payload, EntitlementSnapshotsV1.Json)!;
        var now = EntitlementSnapshotsV1.Instant(businessClock);
        if (ack.Phase == CoverageReplacementExceptionsV1.PrepareKind)
        {
            await HandlePrepareReceiptAsync(row, command, ack, now, ct);
        }
        else if (ack.Phase == CoverageReplacementExceptionsV1.AbortKind)
        {
            await HandleAbortReceiptAsync(row, ack, ct);
        }
        else if (ack.Phase == CoverageReplacementExceptionsV1.ConsumeKind
                && !await HandleConsumeReceiptAsync(row, ack, now, ct))
        {
            return false;
        }

        return await db.Set<EntitlementOutboxRecord>()
            .Where(
                persistedRow => (persistedRow.EventId == ack.EventId
                && persistedRow.AccountId == ack.AccountId))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(
                persistedRow => persistedRow.Status,
                (ack.Outcome == "Refused" ? "NeedsReview" : "Applied"))
            .SetProperty(persistedRow => persistedRow.LeaseToken, (Guid?)null)
            .SetProperty(persistedRow => persistedRow.LeaseExpiresAt, (DateTimeOffset?)null)
            .SetProperty(persistedRow => persistedRow.LastFailure, (string?)null),
                ct) == 1;
    }

    private async Task QueueAbortAsync(
        ApprovalContext row,
        CoverageExceptionCommandV1 command,
        CoverageExceptionReceiptV1 ack,
        string abortReason,
        CancellationToken ct)
    {
        var abortId = await QueueCommandAsync(
                command with
                {
                    EventId = Guid.NewGuid(),
                    Phase = CoverageReplacementExceptionsV1.AbortKind,
                    PrepareDigest = null,
                    ExpectedMerchantPermitDigest = null,
                },
                ct);
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == row.ApprovalId)
                && persistedRow.State == "Preparing"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Aborting")
            .SetProperty(persistedRow => persistedRow.OutcomeReason, abortReason)
            .SetProperty(persistedRow => persistedRow.AbortEvent, abortId)
            .SetProperty(persistedRow => persistedRow.MerchantPermitCount, ack.OutgoingPermitCount)
            .SetProperty(persistedRow => persistedRow.MerchantMaxPermitEnd, ack.MaxPermitValidUntil)
            .SetProperty(persistedRow => persistedRow.MerchantPermitDigest, ack.PermitEvidenceDigest),
                ct);
        await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Preparing"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Aborting")
            .SetProperty(persistedRow => persistedRow.Reason, abortReason),
                ct);
    }

    private async Task HandlePrepareReceiptAsync(
        ApprovalContext row,
        CoverageExceptionCommandV1 command,
        CoverageExceptionReceiptV1 ack,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (row.ApprovalState != "Preparing")
        {
            return;
        }

        if (ack.Outcome == "Refused")
        {
            await MarkApprovalAndExceptionRefusedAsync(row, ack, "Refused", "Blocked", ack.Reason ?? "MerchantRefused", ct);
            return;
        }

        var abortReason = await CheckPreparedStillValidAsync(row, ack, now, ct);
        if (abortReason is not null)
        {
            await QueueAbortAsync(row, command, ack, abortReason, ct);
            return;
        }

        var consumeId = await QueueCommandAsync(
                command with
                {
                    EventId = Guid.NewGuid(),
                    Phase = CoverageReplacementExceptionsV1.ConsumeKind,
                    PrepareDigest = row.Digest,
                    ExpectedMerchantPermitDigest = ack.PermitEvidenceDigest,
                },
                ct);
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == row.ApprovalId)
                && persistedRow.State == "Preparing"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Consuming")
            .SetProperty(persistedRow => persistedRow.ConsumeEvent, consumeId)
            .SetProperty(persistedRow => persistedRow.MerchantPermitCount, ack.OutgoingPermitCount)
            .SetProperty(persistedRow => persistedRow.MerchantMaxPermitEnd, ack.MaxPermitValidUntil)
            .SetProperty(persistedRow => persistedRow.MerchantPermitDigest, ack.PermitEvidenceDigest),
                ct);
        await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Preparing"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Consuming"),
                ct);
    }

    private async Task HandleAbortReceiptAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack, CancellationToken ct)
    {
        if (row.ApprovalState != "Aborting")
        {
            return;
        }

        var approvalState = ack.Outcome == "Aborted" ? "Aborted" : "Refused";
        var reason = ack.Reason ?? "Aborted";
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == row.ApprovalId)
                && persistedRow.State == "Aborting"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, approvalState)
            .SetProperty(
                persistedRow => persistedRow.OutcomeReason,
                persistedRow => (persistedRow.OutcomeReason ?? reason)),
                ct);
        await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Aborting"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Blocked")
            .SetProperty(
                persistedRow => persistedRow.Reason,
                persistedRow => (persistedRow.Reason ?? reason)),
                ct);
    }

    /// <summary>False when the handoff no longer fits the paid slot; the caller then commits nothing.</summary>
    private async Task<bool> HandleConsumeReceiptAsync(
        ApprovalContext row,
        CoverageExceptionReceiptV1 ack,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (row.ApprovalState != "Consuming")
        {
            return true;
        }

        if (ack.Outcome == "Refused")
        {
            await MarkApprovalAndExceptionRefusedAsync(row, ack, "Refused", "Blocked", ack.Reason ?? "ConsumeRefused", ct);
            return true;
        }

        // Lock order: the billing account (held by the caller), then both shops' coverage locks in shop order.
        await grants.LockShopsAsync([row.OutgoingShopId, row.IncomingShopId], ct);
        var effectiveCourtesyStart = row.RequestedEarlyStartAt > now ? row.RequestedEarlyStartAt : now;
        Guid? courtesyGrantId = null;
        Guid? courtesyTermId = null;
        DateTimeOffset? courtesyStartsAt = null;
        if (row.Disposition == CoverageReplacementExceptionsV1.CourtesyBridgeDisposition
                && effectiveCourtesyStart < row.PaidCutoverAt)
        {
            if (await CreateLinkedCourtesyGrantAsync(row, effectiveCourtesyStart, now, ct) is not { } courtesy)
            {
                return false;
            }

            (courtesyGrantId, courtesyTermId) = courtesy;
            courtesyStartsAt = effectiveCourtesyStart;
        }

        await MarkAppliedAsync(row, ack, courtesyGrantId, courtesyTermId, now, ct);
        // Judged after the approval and its courtesy grant are written, so a refusal rolls them back with the receipt.
        var slot = await ReadSlotHandoffAsync(row, ct);
        if (!PaidSlotHandoffPolicy.Admits(slot, row.NormalRenewalAt))
        {
            return false;
        }

        await RecordSlotHandoffAsync(row, ack, slot, (courtesyGrantId, courtesyTermId, courtesyStartsAt), now, ct);
        await db.CheckDeferredConstraintsAsync(ct);
        foreach (var shopId in new[]
        {
            row.OutgoingShopId,
            row.IncomingShopId
        }.Order())
        {
            await publisher.PublishAsync(row.AccountId, shopId, ct);
        }

        return true;
    }

    private async Task MarkAppliedAsync(
        ApprovalContext row,
        CoverageExceptionReceiptV1 ack,
        Guid? courtesyGrantId,
        Guid? courtesyTermId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == row.ApprovalId)
                && persistedRow.State == "Consuming"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Applied")
            .SetProperty(persistedRow => persistedRow.ConsumeReceiptEvent, ack.EventId)
            .SetProperty(persistedRow => persistedRow.CourtesyGrantId, courtesyGrantId)
            .SetProperty(persistedRow => persistedRow.CourtesyTermId, courtesyTermId)
            .SetProperty(persistedRow => persistedRow.AppliedAt, now)
            .SetProperty(persistedRow => persistedRow.MerchantPermitCount, ack.OutgoingPermitCount)
            .SetProperty(persistedRow => persistedRow.MerchantMaxPermitEnd, ack.MaxPermitValidUntil)
            .SetProperty(persistedRow => persistedRow.MerchantPermitDigest, ack.PermitEvidenceDigest),
                ct);
        await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Consuming"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Applied")
            .SetProperty(persistedRow => persistedRow.AppliedAt, now),
                ct);
    }

    private async Task RecordSlotHandoffAsync(
        ApprovalContext row,
        CoverageExceptionReceiptV1 ack,
        PaidSlotHandoffFacts slot,
        (Guid? CourtesyGrantId, Guid? CourtesyTermId, DateTimeOffset? CourtesyStartsAt) courtesy,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (courtesyGrantId, courtesyTermId, courtesyStartsAt) = courtesy;
        var handoffId = Guid.NewGuid();
        {
            var statementRow = CreatePaidSlotHandoffRecordForRecordSlotHandoff(
                    handoffId,
                    row,
                    slot,
                    (courtesyGrantId, courtesyTermId, courtesyStartsAt),
                    ack,
                    now);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            await statementWrite.SaveChangesAsync(ct);
        }
    }

    /// <summary>Null when the incoming shop no longer admits the courtesy window; the caller then commits nothing.</summary>
    private async Task<(Guid GrantId, Guid TermId)?> CreateLinkedCourtesyGrantAsync(
        ApprovalContext row,
        DateTimeOffset startsAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        GrantShopSource incoming = new(row.IncomingShopId, row.IncomingShopName, row.IncomingAffiliationId);
        var coverage = await grants.ReadShopCoverageAsync(row.AccountId, [incoming], startsAt, row.PaidCutoverAt, row.ExceptionId, ct);
        if (ComplimentaryGrantShopPolicy.Check(coverage, 1) is not null)
        {
            return null;
        }

        await db.SetLocalConfigAsync(LicensingSessionSetting.GrantAdminId, row.AdminId.ToString("D"), ct);
        var currentVersion = await grants.ReadRevisionAsync(row.AccountId, ct);
        var grantId = Guid.NewGuid();
        var termId = Guid.NewGuid();
        var reasonText = $"Early replacement courtesy bridge ({row.ExceptionId:D}): {row.ApprovalReason}";
        if (reasonText.Length > ComplimentaryAccessPolicy.MaximumReasonLength)
        {
            reasonText = reasonText[..ComplimentaryAccessPolicy.MaximumReasonLength];
        }

        var facts = new ComplimentaryGrantFacts(
                [row.IncomingShopId],
                startsAt,
                row.PaidCutoverAt,
                row.MemberAllowance,
                reasonText);
        var stored = new StoredComplimentaryGrant(
                grantId,
                termId,
                row.AccountId,
                row.ApprovalId,
                row.AdminId,
                row.SessionId,
                facts,
                currentVersion,
                row.ExpectedSourceHash,
                row.PayloadDigest,
                now,
                [incoming]);
        await grants.SaveCoreAsync(stored, ct);
        return (grantId, termId);
    }

    private async Task MarkApprovalAndExceptionRefusedAsync(
        ApprovalContext row,
        CoverageExceptionReceiptV1 ack,
        string approvalState,
        string exceptionState,
        string reason,
        CancellationToken ct)
    {
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == row.ApprovalId)
                && persistedRow.State == row.ApprovalState))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, approvalState)
            .SetProperty(persistedRow => persistedRow.OutcomeReason, reason)
            .SetProperty(persistedRow => persistedRow.MerchantPermitCount, ack.OutgoingPermitCount)
            .SetProperty(persistedRow => persistedRow.MerchantMaxPermitEnd, ack.MaxPermitValidUntil)
            .SetProperty(persistedRow => persistedRow.MerchantPermitDigest, ack.PermitEvidenceDigest),
                ct);
        await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == row.ExceptionState)
                && new[] { "Preparing", "Consuming" }.Contains(persistedRow.State)))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, exceptionState)
            .SetProperty(persistedRow => persistedRow.Reason, reason),
                ct);
    }

    private sealed record ApprovalContext(
        Guid ApprovalId, Guid ExceptionId, Guid AccountId, Guid TermId, long Generation, Guid AdminId, Guid SessionId,
        Guid OperationKey, string PayloadDigest, string ExpectedSourceHash, long ExpectedGrantVersion,
        string Disposition, string ApprovalReason, DateTimeOffset PrepareExpiresAt, string ApprovalState,
        Guid OutgoingShopId, string OutgoingShopName, Guid OutgoingAffiliationId,
        Guid IncomingShopId, string IncomingShopName, Guid IncomingAffiliationId,
        int MemberAllowance, DateTimeOffset RequestedEarlyStartAt, DateTimeOffset PaidCutoverAt,
        DateTimeOffset NormalRenewalAt, DateTimeOffset? ObservedPermitDeadline, DateTimeOffset ExpiresAt,
        string SourceHash, string ExceptionState, Guid? OutgoingRevokeEvent, Guid? IncomingRevokeEvent,
        byte[] Payload, string Digest);

    private sealed record LivePrepCheck(bool OwnerCurrent, long GrantVersion, DateTimeOffset? LivePermitEnd,
        bool IncomingAffiliated, bool AnyClosed, bool AnySuspended, bool GrantOverlap);
}
