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

    private static string? PrepareRefusal(ApprovalContext row, CoverageExceptionReceiptV1 ack, DateTimeOffset now)
    {
        if (row.ExceptionState != "Preparing")
        {
            return "StateChanged";
        }

        if (row.OutgoingRevokeEvent is not null
                || row.IncomingRevokeEvent is not null)
        {
            return "ConsentRevoked";
        }

        if (now >= row.PaidCutoverAt)
        {
            return "PaidCutoverElapsed";
        }

        if (now >= row.PrepareExpiresAt
                || now >= row.ExpiresAt
                || now >= row.NormalRenewalAt)
        {
            return "PrepareExpired";
        }

        if (ack.MaxPermitValidUntil is { } mEnd
                && (mEnd > row.PaidCutoverAt
                || row.ObservedPermitDeadline is null
                || mEnd > row.ObservedPermitDeadline))
        {
            return "UnseenPermitEvidence";
        }

        return null;
    }

    private async Task<string?> CheckPreparedStillValidAsync(
        ApprovalContext row,
        CoverageExceptionReceiptV1 ack,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (PrepareRefusal(row, ack, now) is { } refusal)
        {
            return refusal;
        }

        var source = await terms.SourceAsync(row.AccountId, row.TermId, now, ct);
        if (source is not { Closed: false, Superseded: false, Suspended: false }
                || source.Hash() != row.SourceHash)
        {
            return "SourceChanged";
        }

        if (!source.Shops.Any(
                s => s.ShopId == row.OutgoingShopId
                && s.RequestId == row.OutgoingAffiliationId))
        {
            return "OutgoingChanged";
        }

        var effectiveCourtesyStart = row.RequestedEarlyStartAt > now ? row.RequestedEarlyStartAt : now;
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var live = await db.Database.SqlQuery<LivePrepCheck>(
                $"""
                SELECT public.coverage_exception_owner_current({row.AccountId}, {row.ExceptionId}) AS owner_current,
                    coalesce((SELECT revision FROM public.complimentary_grant_scopes
                        WHERE account_id = {row.AccountId}), 0) AS grant_version,
                    public.replacement_permit_end({row.AccountId}, {row.OutgoingShopId},
                        {row.OutgoingAffiliationId}, {now}) AS live_permit_end,
                    EXISTS (SELECT FROM public.current_shop_affiliations a WHERE a.account_id = {row.AccountId}
                        AND a.shop_id = {row.IncomingShopId} AND a.request_id = {row.IncomingAffiliationId}) AS incoming_affiliated,
                    EXISTS (SELECT FROM public.active_operational_closure_targets c WHERE c.account_id = {row.AccountId}
                        AND c.shop_id IN ({row.OutgoingShopId}, {row.IncomingShopId})) AS any_closed,
                    EXISTS (SELECT FROM public.active_operational_restrictions r WHERE r.account_id = {row.AccountId}
                        AND r.effective_at <= {now} AND (r.shop_id IS NULL
                            OR r.shop_id IN ({row.OutgoingShopId}, {row.IncomingShopId}))) AS any_suspended,
                    EXISTS (SELECT FROM public.complimentary_grant_shops g WHERE g.shop_id = {row.IncomingShopId}
                        AND g.starts_at < {row.PaidCutoverAt} AND {effectiveCourtesyStart} < g.ends_at) AS grant_overlap
                """)
            .SingleAsync(ct);
        if (!live.OwnerCurrent)
        {
            return "BillingOwnerChanged";
        }

        if (live.GrantVersion != row.ExpectedGrantVersion)
        {
            return "GrantVersionChanged";
        }

        if (!live.IncomingAffiliated
                || live.AnyClosed
                || live.AnySuspended)
        {
            return "SourceChanged";
        }

        if (row.Disposition == CoverageReplacementExceptionsV1.CourtesyBridgeDisposition
                && live.GrantOverlap)
        {
            return "GrantOverlap";
        }

        if (live.LivePermitEnd is { } obsEnd
                && (obsEnd > row.PaidCutoverAt
                || row.ObservedPermitDeadline is null
                || obsEnd > row.ObservedPermitDeadline))
        {
            return "PermitEvidenceChanged";
        }

        return null;
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<PaidSlotHandoffFacts> ReadSlotHandoffAsync(
        ApprovalContext row,
        CancellationToken ct) =>
        db.Database.SqlQuery<PaidSlotHandoffFacts>(
            $"""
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
                """)
        .SingleAsync(ct);

}
