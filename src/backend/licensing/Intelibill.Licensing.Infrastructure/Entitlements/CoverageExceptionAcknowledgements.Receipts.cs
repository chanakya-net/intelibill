using System.Text.Json;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class CoverageExceptionAcknowledgements
{
    internal async Task<bool> ApplyReceiptAsync(CoverageExceptionReceiptV1 ack, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<ApprovalContext>($"""
            SELECT a.approval_id, a.exception_id, a.account_id, a.term_id, a.generation, a.admin_id, a.session_id,
                a.operation_key, a.payload_digest, a.expected_source_hash, a.expected_grant_version, a.disposition,
                a.reason AS approval_reason, a.prepare_expires_at, a.state AS approval_state,
                e.outgoing_shop_id, e.outgoing_shop_name, e.outgoing_affiliation_id,
                e.incoming_shop_id, e.incoming_shop_name, e.incoming_affiliation_id,
                e.member_allowance, e.requested_early_start_at, e.paid_cutover_at, e.normal_renewal_at,
                e.observed_permit_deadline, e.expires_at, e.source_hash, e.state AS exception_state,
                e.outgoing_revoke_event, e.incoming_revoke_event,
                m.payload, m.digest
            FROM public.coverage_replacement_exception_approvals a
            JOIN public.coverage_replacement_exceptions e USING (exception_id, account_id)
            JOIN public.entitlement_messages m ON m.account_id = a.account_id AND m.event_id = {ack.EventId}
            WHERE a.account_id = {ack.AccountId} AND a.exception_id = {ack.ExceptionId}
                AND a.approval_id = {ack.ApprovalId} AND a.term_id = {ack.TermId} AND a.generation = {ack.Generation}
                AND m.kind = {ack.Phase} AND m.shop_id = {ack.RoutingShopId}
                AND (a.prepare_event = {ack.EventId} OR a.consume_event = {ack.EventId} OR a.abort_event = {ack.EventId})
            """).SingleOrDefaultAsync(ct);
        if (row is null || row.Digest != ack.CommandDigest)
            return false;

        var command = JsonSerializer.Deserialize<CoverageExceptionCommandV1>(row.Payload, EntitlementSnapshotsV1.Json)!;
        var now = EntitlementSnapshotsV1.Instant(businessClock);
        if (ack.Phase == CoverageReplacementExceptionsV1.PrepareKind)
            await HandlePrepareReceiptAsync(row, command, ack, now, ct);
        else if (ack.Phase == CoverageReplacementExceptionsV1.AbortKind)
            await HandleAbortReceiptAsync(row, ack, ct);
        else if (ack.Phase == CoverageReplacementExceptionsV1.ConsumeKind && !await HandleConsumeReceiptAsync(row, ack, now, ct))
            return false;

        return await db.Database.ExecuteSqlAsync($"""
            UPDATE public.entitlement_outbox
            SET status = {(ack.Outcome == "Refused" ? "NeedsReview" : "Applied")},
                lease_token = NULL, lease_expires_at = NULL, last_failure = NULL
            WHERE event_id = {ack.EventId} AND account_id = {ack.AccountId}
            """, ct) == 1;
    }

    private async Task HandlePrepareReceiptAsync(ApprovalContext row, CoverageExceptionCommandV1 command,
        CoverageExceptionReceiptV1 ack, DateTimeOffset now, CancellationToken ct)
    {
        if (row.ApprovalState != "Preparing") return;
        if (ack.Outcome == "Refused")
        {
            await MarkApprovalAndExceptionRefusedAsync(row, ack, "Refused", "Blocked", ack.Reason ?? "MerchantRefused", ct);
            return;
        }

        var abortReason = await CheckPreparedStillValidAsync(row, ack, now, ct);
        if (abortReason is not null)
        {
            var abortId = await QueueCommandAsync(command with
            {
                EventId = Guid.NewGuid(), Phase = CoverageReplacementExceptionsV1.AbortKind,
                PrepareDigest = null, ExpectedMerchantPermitDigest = null,
            }, ct);
            await db.Database.ExecuteSqlAsync($"""
                UPDATE public.coverage_replacement_exception_approvals
                SET state = 'Aborting', outcome_reason = {abortReason}, abort_event = {abortId},
                    merchant_permit_count = {ack.OutgoingPermitCount}, merchant_max_permit_end = {ack.MaxPermitValidUntil}::timestamptz,
                    merchant_permit_digest = {ack.PermitEvidenceDigest}
                WHERE account_id = {row.AccountId} AND approval_id = {row.ApprovalId} AND state = 'Preparing'
                """, ct);
            await db.Database.ExecuteSqlAsync($"""
                UPDATE public.coverage_replacement_exceptions SET state = 'Aborting', reason = {abortReason}
                WHERE account_id = {row.AccountId} AND exception_id = {row.ExceptionId} AND state = 'Preparing'
                """, ct);
            return;
        }

        var consumeId = await QueueCommandAsync(command with
        {
            EventId = Guid.NewGuid(), Phase = CoverageReplacementExceptionsV1.ConsumeKind,
            PrepareDigest = row.Digest, ExpectedMerchantPermitDigest = ack.PermitEvidenceDigest,
        }, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exception_approvals
            SET state = 'Consuming', consume_event = {consumeId},
                merchant_permit_count = {ack.OutgoingPermitCount}, merchant_max_permit_end = {ack.MaxPermitValidUntil}::timestamptz,
                merchant_permit_digest = {ack.PermitEvidenceDigest}
            WHERE account_id = {row.AccountId} AND approval_id = {row.ApprovalId} AND state = 'Preparing'
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exceptions SET state = 'Consuming'
            WHERE account_id = {row.AccountId} AND exception_id = {row.ExceptionId} AND state = 'Preparing'
            """, ct);
    }

    private async Task<string?> CheckPreparedStillValidAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack,
        DateTimeOffset now, CancellationToken ct)
    {
        if (row.ExceptionState != "Preparing") return "StateChanged";
        if (row.OutgoingRevokeEvent is not null || row.IncomingRevokeEvent is not null) return "ConsentRevoked";
        if (now >= row.PaidCutoverAt) return "PaidCutoverElapsed";
        if (now >= row.PrepareExpiresAt || now >= row.ExpiresAt || now >= row.NormalRenewalAt) return "PrepareExpired";
        if (ack.MaxPermitValidUntil is { } mEnd && (mEnd > row.PaidCutoverAt
            || row.ObservedPermitDeadline is null || mEnd > row.ObservedPermitDeadline))
            return "UnseenPermitEvidence";

        var source = await terms.SourceAsync(row.AccountId, row.TermId, now, ct);
        if (source is not { Closed: false, Superseded: false, Suspended: false } || source.Hash() != row.SourceHash)
            return "SourceChanged";
        if (!source.Shops.Any(s => s.ShopId == row.OutgoingShopId && s.RequestId == row.OutgoingAffiliationId))
            return "OutgoingChanged";

        var effectiveCourtesyStart = row.RequestedEarlyStartAt > now ? row.RequestedEarlyStartAt : now;
        var live = await db.Database.SqlQuery<LivePrepCheck>($"""
            SELECT public.coverage_exception_owner_current({row.AccountId}, {row.ExceptionId}) AS owner_current,
                coalesce((SELECT revision FROM public.complimentary_grant_scopes WHERE account_id = {row.AccountId}), 0) AS grant_version,
                public.replacement_permit_end({row.AccountId}, {row.OutgoingShopId}, {row.OutgoingAffiliationId}, {now}) AS live_permit_end,
                EXISTS (SELECT FROM public.current_shop_affiliations a WHERE a.account_id = {row.AccountId}
                    AND a.shop_id = {row.IncomingShopId} AND a.request_id = {row.IncomingAffiliationId}) AS incoming_affiliated,
                EXISTS (SELECT FROM public.active_operational_closure_targets c WHERE c.account_id = {row.AccountId}
                    AND c.shop_id IN ({row.OutgoingShopId}, {row.IncomingShopId})) AS any_closed,
                EXISTS (SELECT FROM public.active_operational_restrictions r WHERE r.account_id = {row.AccountId}
                    AND r.effective_at <= {now} AND (r.shop_id IS NULL OR r.shop_id IN ({row.OutgoingShopId}, {row.IncomingShopId}))) AS any_suspended,
                EXISTS (SELECT FROM public.complimentary_grant_shops g WHERE g.shop_id = {row.IncomingShopId}
                    AND g.starts_at < {row.PaidCutoverAt} AND {effectiveCourtesyStart} < g.ends_at) AS grant_overlap
            """).SingleAsync(ct);

        if (!live.OwnerCurrent) return "BillingOwnerChanged";
        if (live.GrantVersion != row.ExpectedGrantVersion) return "GrantVersionChanged";
        if (!live.IncomingAffiliated || live.AnyClosed || live.AnySuspended) return "SourceChanged";
        if (row.Disposition == CoverageReplacementExceptionsV1.CourtesyBridgeDisposition && live.GrantOverlap)
            return "GrantOverlap";
        if (live.LivePermitEnd is { } obsEnd && (obsEnd > row.PaidCutoverAt
            || row.ObservedPermitDeadline is null || obsEnd > row.ObservedPermitDeadline))
            return "PermitEvidenceChanged";
        return null;
    }

    private async Task HandleAbortReceiptAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack, CancellationToken ct)
    {
        if (row.ApprovalState != "Aborting") return;
        var approvalState = ack.Outcome == "Aborted" ? "Aborted" : "Refused";
        var reason = ack.Reason ?? "Aborted";
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exception_approvals
            SET state = {approvalState}, outcome_reason = coalesce(outcome_reason, {reason})
            WHERE account_id = {row.AccountId} AND approval_id = {row.ApprovalId} AND state = 'Aborting'
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exceptions
            SET state = 'Blocked', reason = coalesce(reason, {reason})
            WHERE account_id = {row.AccountId} AND exception_id = {row.ExceptionId} AND state = 'Aborting'
            """, ct);
    }

    /// <summary>False when the handoff no longer fits the paid slot; the caller then commits nothing.</summary>
    private async Task<bool> HandleConsumeReceiptAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack,
        DateTimeOffset now, CancellationToken ct)
    {
        if (row.ApprovalState != "Consuming") return true;
        if (ack.Outcome == "Refused")
        {
            await MarkApprovalAndExceptionRefusedAsync(row, ack, "Refused", "Blocked", ack.Reason ?? "ConsumeRefused", ct);
            return true;
        }

        // Lock order: the billing account (held by the caller), then both shops' coverage locks in shop order.
        await grants.LockShopsAsync([row.OutgoingShopId, row.IncomingShopId], ct);
        await db.Database.ExecuteSqlAsync($"""
            SELECT set_config('app.coverage_exception_applying_id', {row.ExceptionId.ToString("D")}, true)
            """, ct);

        var effectiveCourtesyStart = row.RequestedEarlyStartAt > now ? row.RequestedEarlyStartAt : now;
        Guid? courtesyGrantId = null;
        Guid? courtesyTermId = null;
        DateTimeOffset? courtesyStartsAt = null;
        if (row.Disposition == CoverageReplacementExceptionsV1.CourtesyBridgeDisposition
            && effectiveCourtesyStart < row.PaidCutoverAt)
        {
            if (await CreateLinkedCourtesyGrantAsync(row, effectiveCourtesyStart, now, ct) is not { } courtesy)
                return false;
            (courtesyGrantId, courtesyTermId) = courtesy;
            courtesyStartsAt = effectiveCourtesyStart;
        }

        await MarkAppliedAsync(row, ack, courtesyGrantId, courtesyTermId, now, ct);
        // Judged after the approval and its courtesy grant are written, so a refusal rolls them back with the receipt.
        var slot = await ReadSlotHandoffAsync(row, ct);
        if (!PaidSlotHandoffPolicy.Admits(slot, row.NormalRenewalAt))
            return false;
        await RecordSlotHandoffAsync(row, ack, slot, courtesyGrantId, courtesyTermId, courtesyStartsAt, now, ct);
        await db.Database.ExecuteSqlRawAsync("SET CONSTRAINTS ALL IMMEDIATE", ct);
        foreach (var shopId in new[] { row.OutgoingShopId, row.IncomingShopId }.Order())
            await publisher.PublishAsync(row.AccountId, shopId, ct);
        return true;
    }

    private Task<PaidSlotHandoffFacts> ReadSlotHandoffAsync(ApprovalContext row, CancellationToken ct) =>
        db.Database.SqlQuery<PaidSlotHandoffFacts>($"""
            SELECT i.slot_origin_shop_id, i.interval_starts_at AS previous_starts_at,
                (SELECT count(*)::int + 1 FROM public.paid_slot_handoffs h
                 WHERE h.account_id = {row.AccountId} AND h.term_id = {row.TermId}
                     AND h.slot_origin_shop_id = i.slot_origin_shop_id) AS slot_generation,
                public.term_effective_paid_through({row.AccountId}, {row.TermId}) AS effective_paid_through,
                public.shop_has_conflicting_paid_coverage({row.AccountId}, {row.IncomingShopId}, NULL, {row.PaidCutoverAt},
                    public.term_effective_access_end({row.AccountId}, {row.TermId})) AS incoming_has_paid_coverage
            FROM (SELECT 1) one
            LEFT JOIN public.term_paid_slot_intervals({row.AccountId}, {row.TermId}) i
                ON i.shop_id = {row.OutgoingShopId} AND i.affiliation_request_id = {row.OutgoingAffiliationId}
                    AND i.is_final_holder
            """).SingleAsync(ct);

    private async Task MarkAppliedAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack,
        Guid? courtesyGrantId, Guid? courtesyTermId, DateTimeOffset now, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exception_approvals
            SET state = 'Applied', consume_receipt_event = {ack.EventId},
                courtesy_grant_id = {courtesyGrantId}::uuid, courtesy_term_id = {courtesyTermId}::uuid,
                applied_at = {now},
                merchant_permit_count = {ack.OutgoingPermitCount},
                merchant_max_permit_end = {ack.MaxPermitValidUntil}::timestamptz,
                merchant_permit_digest = {ack.PermitEvidenceDigest}
            WHERE account_id = {row.AccountId} AND approval_id = {row.ApprovalId} AND state = 'Consuming'
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exceptions
            SET state = 'Applied', applied_at = {now}
            WHERE account_id = {row.AccountId} AND exception_id = {row.ExceptionId} AND state = 'Consuming'
            """, ct);
    }

    private async Task RecordSlotHandoffAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack, PaidSlotHandoffFacts slot,
        Guid? courtesyGrantId, Guid? courtesyTermId, DateTimeOffset? courtesyStartsAt, DateTimeOffset now, CancellationToken ct)
    {
        var handoffId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.paid_slot_handoffs (
                handoff_id, exception_id, approval_id, generation, account_id, term_id,
                slot_origin_shop_id, slot_generation,
                outgoing_shop_id, outgoing_affiliation_id, incoming_shop_id, incoming_affiliation_id,
                previous_starts_at, cutover_at, original_ends_at,
                courtesy_grant_id, courtesy_term_id, courtesy_starts_at, consume_receipt_event, recorded_at)
            VALUES ({handoffId}, {row.ExceptionId}, {row.ApprovalId}, {row.Generation}, {row.AccountId}, {row.TermId},
                {slot.SlotOriginShopId}, {slot.SlotGeneration},
                {row.OutgoingShopId}, {row.OutgoingAffiliationId}, {row.IncomingShopId}, {row.IncomingAffiliationId},
                {slot.PreviousStartsAt}, {row.PaidCutoverAt}, {row.NormalRenewalAt},
                {courtesyGrantId}::uuid, {courtesyTermId}::uuid, {courtesyStartsAt}::timestamptz, {ack.EventId}, {now})
            """, ct);
    }

    /// <summary>Null when the incoming shop no longer admits the courtesy window; the caller then commits nothing.</summary>
    private async Task<(Guid GrantId, Guid TermId)?> CreateLinkedCourtesyGrantAsync(ApprovalContext row,
        DateTimeOffset startsAt, DateTimeOffset now, CancellationToken ct)
    {
        GrantShopSource incoming = new(row.IncomingShopId, row.IncomingShopName, row.IncomingAffiliationId);
        var coverage = await grants.ReadShopCoverageAsync(row.AccountId, [incoming], startsAt, row.PaidCutoverAt,
            row.ExceptionId, ct);
        if (ComplimentaryGrantShopPolicy.Check(coverage, 1) is not null)
            return null;
        await db.Database.ExecuteSqlAsync($"""
            SELECT set_config('app.grant_admin_id', {row.AdminId.ToString("D")}, true)
            """, ct);
        var currentVersion = await grants.ReadRevisionAsync(row.AccountId, ct);
        var grantId = Guid.NewGuid();
        var termId = Guid.NewGuid();
        var reasonText = $"Early replacement courtesy bridge ({row.ExceptionId:D}): {row.ApprovalReason}";
        if (reasonText.Length > ComplimentaryAccessPolicy.MaximumReasonLength)
            reasonText = reasonText[..ComplimentaryAccessPolicy.MaximumReasonLength];

        var facts = new ComplimentaryGrantFacts([row.IncomingShopId], startsAt, row.PaidCutoverAt,
            row.MemberAllowance, reasonText);
        var stored = new StoredComplimentaryGrant(grantId, termId, row.AccountId, row.ApprovalId, row.AdminId,
            row.SessionId, facts, currentVersion, row.ExpectedSourceHash, row.PayloadDigest, now, [incoming]);
        await grants.SaveCoreAsync(stored, ct);
        return (grantId, termId);
    }

    private async Task MarkApprovalAndExceptionRefusedAsync(ApprovalContext row, CoverageExceptionReceiptV1 ack,
        string approvalState, string exceptionState, string reason, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exception_approvals
            SET state = {approvalState}, outcome_reason = {reason},
                merchant_permit_count = {ack.OutgoingPermitCount},
                merchant_max_permit_end = {ack.MaxPermitValidUntil}::timestamptz,
                merchant_permit_digest = {ack.PermitEvidenceDigest}
            WHERE account_id = {row.AccountId} AND approval_id = {row.ApprovalId} AND state = {row.ApprovalState}
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_replacement_exceptions
            SET state = {exceptionState}, reason = {reason}
            WHERE account_id = {row.AccountId} AND exception_id = {row.ExceptionId} AND state = {row.ExceptionState}
            """, ct);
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
