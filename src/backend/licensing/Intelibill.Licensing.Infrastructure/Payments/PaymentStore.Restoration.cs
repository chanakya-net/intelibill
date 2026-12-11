using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{
    public async Task<PaymentRestorationEvidence> ReadRestorationEvidenceAsync(Guid account, DateTimeOffset at, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var rows = await db.Database.SqlQuery<RestorationHeadRow>($"""
            SELECT h.revision, h.upstream_verified_at, h.restriction, h.released_revision,
                r.effective_at, r.customer_explanation
            FROM public.entitlement_account_heads h
            LEFT JOIN public.active_operational_restrictions r ON r.account_id = h.account_id AND r.shop_id IS NULL
                AND r.mode = h.restriction AND r.recorded_at <= {at}
            WHERE h.account_id = {account} FOR UPDATE OF h
            """).ToListAsync(ct);
        var head = rows.SingleOrDefault();
        return new(at, head is null ? null : new AccountRestrictionSnapshotV1(head.Revision, head.UpstreamVerifiedAt,
            head.Restriction, head.ReleasedRevision, head.EffectiveAt is { } effectiveAt
                ? new(head.Restriction, effectiveAt, head.CustomerExplanation!) : null), transport.HasPublicationRoute());
    }

    private sealed record RestorationHeadRow(long Revision, DateTimeOffset UpstreamVerifiedAt, string Restriction, long? ReleasedRevision,
        DateTimeOffset? EffectiveAt, string? CustomerExplanation);

    public Task<PaymentRestorationHold?> FindRestorationHoldAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Set<PaymentRestorationHoldRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OrderId == order))
        .Select(
            persistedRow => new PaymentRestorationHold(
            (Guid?)persistedRow.AttemptId,
            (Guid?)persistedRow.ManualReceiptId,
            persistedRow.EffectiveAt,
            persistedRow.HeldAt,
            (long?)persistedRow.AccountRevision,
            persistedRow.Restriction))
        .SingleOrDefaultAsync(ct);

    public async Task RecordRestorationHoldAsync(
        Guid account,
        Guid order,
        (Guid? Attempt, Guid? Receipt) payment,
        DateTimeOffset effectiveAt,
        PaymentRestorationEvidence evidence,
        CancellationToken ct)
    {
        var (attempt, receipt) = payment;
        var statementRow = CreatePaymentRestorationHoldRecordForRecordRestorationHold(
            account,
            order,
            attempt,
            receipt,
            effectiveAt,
            evidence);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        await statementWrite.SaveChangesAsync(ct);
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<ServiceRestorationAdjustmentV1?> ReadAdjustmentAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Database.SqlQuery<ServiceRestorationAdjustmentV1>(
            $"""
                            SELECT count(*) OVER ()::int AS count, g.grant_id, g.starts_at, g.ends_at, g.business_reference AS reference
                            FROM public.service_restoration_adjustments a
                            JOIN public.complimentary_grants g USING (account_id, grant_id)
                            WHERE a.account_id = {account} AND a.order_id = {order}
                            ORDER BY g.granted_version DESC LIMIT 1
                            """)
        .SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private Task<List<PaymentShopDelivery>> ReadRequiredDeliveriesAsync(
        Guid account,
        Guid order,
        DateTimeOffset? startsAt,
        CancellationToken ct) =>
        db.Database.SqlQuery<PaymentShopDelivery>(
            $"""
                            SELECT d.shop_id, CASE WHEN f.ready_at < {startsAt} THEN post_start.revision
                                ELSE d.shop_revision END AS shop_revision,
                                link.replacement_id IS NOT NULL AND NOT EXISTS (
                                    SELECT FROM public.applied_entitlement_shop_receipts ack
                                    JOIN public.entitlement_snapshots s USING(account_id,shop_id,affiliation_request_id,shop_revision)
                                    JOIN public.entitlement_messages m ON m.event_id=s.event_id
                                    JOIN public.entitlement_merchant_inbox i ON i.event_id=s.event_id AND i.kind='Acknowledgement'
                                    CROSS JOIN LATERAL (SELECT convert_from(m.payload,'UTF8')::jsonb->'shop' AS shop) h
                                    WHERE s.account_id=d.account_id AND s.shop_id=d.shop_id AND s.shop_revision>=d.shop_revision
                                        AND convert_from(i.payload,'UTF8')::jsonb->>'activatedReplacementId'=link.replacement_id::text
                                        AND h.shop->>'replacementId'=link.replacement_id::text
                                        AND h.shop->>'state' IN ('Active','Grace')
                                ) AS awaiting_replacement_receipt
                            FROM public.payment_fulfilment_deliveries d
                            LEFT JOIN public.payment_fulfilment_shops link USING(account_id,order_id,shop_id)
                            LEFT JOIN public.paid_fresh_starts f USING (account_id, order_id)
                            LEFT JOIN LATERAL (
                                SELECT s.shop_revision AS revision
                                FROM public.entitlement_snapshots s JOIN public.entitlement_messages m USING (event_id)
                                WHERE f.ready_at < {startsAt} AND s.account_id = d.account_id AND s.shop_id = d.shop_id
                                    AND s.shop_revision >= d.shop_revision
                                    AND (convert_from(m.payload, 'UTF8')::jsonb->'shop'->>'upstreamVerifiedAt')::timestamptz >= {startsAt}
                                ORDER BY s.shop_revision LIMIT 1
                            ) post_start ON true
                            WHERE d.account_id = {account} AND d.order_id = {order} ORDER BY d.shop_id
                            """)
        .ToListAsync(ct);

    private Task<int> RecordFreshStartAsync(PaymentFulfilment fulfilment, CancellationToken ct)
    {
        var fresh = fulfilment.Fresh!;
        var head = fresh.Evidence.Head!;
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.paid_fresh_starts (account_id, order_id, term_id, kind, effective_at, ready_at,
                account_revision, released_revision, upstream_verified_at)
            VALUES ({fulfilment.AccountId}, {fulfilment.OrderId}, {fulfilment.Term.TermId}, {fresh.Kind}, {fresh.EffectiveAt},
                {fresh.Evidence.At}, {head.Revision}, {head.ReleasedRevision}, {head.UpstreamVerifiedAt})
            """, ct);
    }

    /// <summary>Converts the order's accepted trials; false when one of them changed since the order was accepted.</summary>
    private async Task<bool> RecordTrialConversionsAsync(PaymentFulfilment fulfilment, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var trials = await db.Database.SqlQuery<TrialConversionFacts>(
                $"""
                            SELECT s.shop_id, s.revision AS source_revision, s.ends_at AS source_ends_at,
                                h.starts_at AS trial_starts_at, h.ends_at AS trial_ends_at,
                                e.revision AS extension_revision, e.ends_at AS extension_ends_at,
                                EXISTS (SELECT FROM public.payment_fulfilment_shops p WHERE p.account_id = s.account_id
                                    AND p.order_id = s.order_id AND p.shop_id = s.shop_id) AS already_linked
                            FROM public.checkout_trial_sources s
                            LEFT JOIN public.trial_history h ON h.account_id = s.account_id AND h.shop_id = s.shop_id
                            LEFT JOIN LATERAL (SELECT x.revision, x.ends_at FROM public.trial_extensions x
                                WHERE x.account_id = h.account_id AND x.shop_id = h.shop_id ORDER BY x.revision DESC LIMIT 1) e ON true
                            WHERE s.account_id = {fulfilment.AccountId} AND s.order_id = {fulfilment.OrderId}
                            """)
            .ToListAsync(ct);
        if (!trials.TrueForAll(
                trial => PaymentTrialConversionPolicy.Converts(trial, fulfilment.Term.StartsAt)))
        {
            return false;
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.payment_trial_conversions (account_id, order_id, shop_id, trial_term_id, paid_starts_at)
                            SELECT account_id, order_id, shop_id, trial_term_id, {fulfilment.Term.StartsAt}
                            FROM public.checkout_trial_sources WHERE account_id = {fulfilment.AccountId} AND order_id = {fulfilment.OrderId}
                            """,
                ct);
        return true;
    }

    private Task<int> RefreshRestorationHeadAsync(
        PaymentFulfilment fulfilment,
        CancellationToken ct) =>
        db.Set<EntitlementAccountHeadRecord>()
        .Where(
            persistedRow => (persistedRow.AccountId == fulfilment.AccountId
            && persistedRow.UpstreamVerifiedAt < fulfilment.At))
        .ExecuteUpdateAsync(
            setters => setters
        .SetProperty(persistedRow => persistedRow.UpstreamVerifiedAt, fulfilment.At)
        .SetProperty(
            persistedRow => persistedRow.Revision,
            persistedRow => persistedRow.Revision + 1),
            ct);
}
