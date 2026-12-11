using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

/// <summary>
/// Reads back a payment fulfilment written in the current transaction, with the order, money source, fresh start,
/// prior term and applied reduction it must agree with. Facts only; <see cref="PaymentFulfilmentCompletenessPolicy"/>
/// decides.
/// </summary>
internal static class PaymentFulfilmentEvidenceReader
{

    /// <summary>Null when the fulfilment, its order or its paid term is missing.</summary>
    internal static async Task<PaymentFulfilmentEvidence?> ReadAsync(
        LicensingDbContext db,
        Guid account,
        Guid order,
        CancellationToken ct)
    {
        var fulfilment = await ReadFulfilmentAsync(db, account, order, ct);
        if (fulfilment is null)
        {
            return null;
        }

        var payment = await ReadPaymentAsync(db, account, order, fulfilment, ct);
        var fresh = await db.Set<PaidFreshStartRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.AccountId == account
                && persistedRow.OrderId == order))
            .Select(
                persistedRow => new FreshStartFacts(
                persistedRow.Kind,
                persistedRow.TermId,
                persistedRow.ReadyAt,
                persistedRow.EffectiveAt,
                (long?)persistedRow.ReleasedRevision))
            .SingleOrDefaultAsync(ct);
        var hold = await db.Set<PaymentRestorationHoldRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.AccountId == account
                && persistedRow.OrderId == order))
            .Select(
                persistedRow => new RestorationHoldFacts(
                (Guid?)persistedRow.AttemptId,
                (Guid?)persistedRow.ManualReceiptId,
                persistedRow.HeldAt,
                persistedRow.Restriction,
                (long?)persistedRow.AccountRevision))
            .SingleOrDefaultAsync(ct);
        var conversions = await db.Set<PaymentTrialConversionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.OrderId == order)
                && persistedRow.PaidStartsAt == fulfilment.TermStartsAt))
            .CountAsync(ct);
        var reduction = await ReadAppliedReductionAsync(db, account, order, fulfilment, ct);
        var prior = fulfilment.PredecessorTermId is { } term ? await ReadPredecessorAsync(db, account, term, ct) : null;
        long? funded = null;
        if (fulfilment.PredecessorTermId is { } predecessor
                && fulfilment.OrderCreditPaise is { } credit)
        {
            var funding = await PlanSwitchFunding.ReadAsync(db, account, predecessor, order, ct);
            if (funding?.HasRecordedAllocations(credit) == true)
            {
                funded = funding.AmountPaise;
            }
        }

        return new(fulfilment, payment, fresh, hold, conversions, prior, reduction, funded);
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private static Task<FulfilledPaymentFacts?> ReadFulfilmentAsync(LicensingDbContext db, Guid account, Guid order,
        CancellationToken ct) => db.Database.SqlQuery<FulfilledPaymentFacts>($"""
            SELECT f.attempt_id, f.manual_receipt_id, f.term_id, f.fulfilled_at, f.predecessor_term_id, f.payment_effective_at,
                f.grace_days_included, q.amount_paise AS order_amount_paise, (q.snapshot->>'capacity')::int AS order_capacity,
                q.shop_count AS order_shop_count, q.snapshot->>'startRule' AS order_start_rule,
                q.snapshot->>'period' AS order_period, q.snapshot->'freshStart' IS NOT NULL AS order_quoted_fresh_start,
                (q.snapshot->'freshStart'->>'trialShopCount')::int AS order_trial_shop_count, q.term_id AS order_term_id,
                t.basis AS term_basis, t.price_paise AS term_price_paise, t.billing_period AS term_period,
                t.anchor_local AS term_anchor_local, t.time_zone AS term_time_zone,
                t.calendar_version AS term_calendar_version, t.period_ordinal AS term_ordinal,
                t.member_allowance AS term_member_allowance, c.capacity AS term_capacity, c.mode AS term_mode,
                c.starts_at AS term_starts_at, c.ends_at AS term_ends_at,
                (SELECT count(*)::int FROM public.payment_fulfilment_shops l
                    WHERE l.account_id = f.account_id AND l.order_id = f.order_id) AS linked_shops,
                v.captured_at, f.plan_switch_at, q.created_at AS order_created_at, q.expires_at AS order_expires_at,
                (q.snapshot->'planSwitch'->>'newPricePaise')::bigint AS order_new_price_paise,
                (q.snapshot->'planSwitch'->>'creditPaise')::bigint AS order_credit_paise,
                (q.snapshot->'planSwitch'->>'priorPricePaise')::bigint AS order_prior_price_paise,
                (q.snapshot->'planSwitch'->>'priorStartsAt')::timestamptz AS order_prior_starts_at,
                (q.snapshot->'planSwitch'->>'priorEndsAt')::timestamptz AS order_prior_ends_at,
                (q.snapshot->>'membersPerShop')::int AS order_members_per_shop,
                CASE WHEN f.plan_switch_at IS NOT NULL THEN EXISTS (
                    SELECT er.shop_id, er.affiliation_request_id
                    FROM public.term_effective_roster(f.account_id, f.predecessor_term_id, NULL) er
                    EXCEPT SELECT l.shop_id, l.affiliation_request_id FROM public.payment_fulfilment_shops l
                        WHERE l.account_id=f.account_id AND l.order_id=f.order_id
                ) ELSE false END AS missing_prior_shop
            FROM public.payment_fulfilments f
            JOIN public.checkout_orders q ON q.account_id = f.account_id AND q.order_id = f.order_id
            JOIN public.subscription_term_facts t ON t.account_id = f.account_id AND t.term_id = f.term_id
            JOIN public.subscription_coverage_terms c ON c.account_id = f.account_id AND c.term_id = f.term_id
            LEFT JOIN public.verified_payments v ON v.attempt_id = f.attempt_id
            WHERE f.account_id = {account} AND f.order_id = {order}
            """).SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private static Task<FulfilmentPaymentFacts> ReadPaymentAsync(LicensingDbContext db, Guid account, Guid order,
        FulfilledPaymentFacts f, CancellationToken ct) => db.Database.SqlQuery<FulfilmentPaymentFacts>($"""
            SELECT EXISTS (SELECT FROM public.payment_events e WHERE e.attempt_id = {f.AttemptId}::uuid
                    AND e.account_id = {account} AND e.order_id = {order} AND e.kind = 'OrderFulfilled') AS attempt_fulfilled_event,
                r.receipt_id IS NOT NULL AS receipt_found, r.term_id AS receipt_term_id,
                r.review_reason AS receipt_review_reason, r.received_at AS receipt_received_at,
                EXISTS (SELECT FROM public.payment_restoration_holds h WHERE h.account_id = r.account_id
                    AND h.order_id = r.order_id AND h.manual_receipt_id = r.receipt_id) AS receipt_held,
                EXISTS (SELECT FROM public.unmatched_payments c JOIN public.payment_review_decisions d USING (account_id, case_id)
                    WHERE c.account_id = r.account_id AND c.order_id = r.order_id AND c.manual_receipt_id = r.receipt_id
                        AND c.classification = 'CoverageChanged' AND c.observed_amount_paise = r.amount_paise
                        AND c.observed_currency = r.currency AND c.captured_at = r.received_at
                        AND d.action = 'RecoverAcceptedTerms' AND d.term_id = {f.TermId}) AS receipt_coverage_recovered,
                EXISTS (SELECT FROM public.unmatched_payments c
                    JOIN public.verified_payments v ON v.attempt_id = c.attempt_id
                        AND v.provider_payment_reference = c.provider_payment_reference AND v.account_id = c.account_id
                    WHERE c.account_id = {account} AND c.order_id = {order} AND c.attempt_id = {f.AttemptId}::uuid
                        AND c.classification = 'CoverageChanged'
                        AND NOT EXISTS (SELECT FROM public.payment_restoration_holds h WHERE h.account_id = c.account_id
                            AND h.order_id = c.order_id AND h.attempt_id = c.attempt_id)
                        AND NOT EXISTS (SELECT FROM public.payment_review_decisions d WHERE d.account_id = c.account_id
                            AND d.case_id = c.case_id AND d.action = 'RecoverAcceptedTerms' AND d.term_id = {f.TermId})
                ) AS unrecovered_coverage_case,
                EXISTS (SELECT FROM public.unmatched_payments c JOIN public.payment_review_decisions d USING (account_id, case_id)
                    WHERE c.account_id = {account} AND c.order_id = {order}
                        AND (c.attempt_id = {f.AttemptId}::uuid OR c.manual_receipt_id = {f.ManualReceiptId}::uuid)
                        AND c.classification = 'RestorationPending'
                        AND d.action IN ('RecordNoAccessDecision', 'ReferForRefundReview')) AS refused_restoration_case
            FROM (SELECT 1) one
            LEFT JOIN public.manual_payment_receipts r ON r.receipt_id = {f.ManualReceiptId}::uuid AND r.account_id = {account}
                AND r.order_id = {order}
            """).SingleAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private static Task<AppliedReductionFacts?> ReadAppliedReductionAsync(LicensingDbContext db, Guid account, Guid order,
        FulfilledPaymentFacts f, CancellationToken ct) => db.Database.SqlQuery<AppliedReductionFacts>($"""
            SELECT r.target_capacity, r.target_mode, r.target_member_allowance, r.retained_shop_count,
                (SELECT count(*)::int FROM public.payment_fulfilment_shops l
                    JOIN public.scheduled_capacity_reduction_shops rs ON rs.account_id = l.account_id
                        AND rs.schedule_id = r.schedule_id AND rs.shop_id = l.shop_id
                        AND rs.affiliation_request_id = l.affiliation_request_id AND rs.retained
                    WHERE l.account_id = r.account_id AND l.order_id = r.order_id) AS retained_links
            FROM public.scheduled_capacity_reductions r
            WHERE r.account_id = {account} AND r.order_id = {order} AND r.term_id = {f.PredecessorTermId}::uuid
                AND r.successor_term_id = {f.TermId} AND r.state = 'Applied' AND r.consume_event IS NOT NULL
                AND r.attempt_id IS NOT DISTINCT FROM {f.AttemptId}::uuid
                AND r.receipt_id IS NOT DISTINCT FROM {f.ManualReceiptId}::uuid
                AND EXISTS (SELECT FROM public.entitlement_merchant_inbox e
                    WHERE e.account_id = r.account_id AND e.event_id = r.consume_event AND e.kind = 'ReductionReceipt')
            """).SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private static Task<PredecessorTermFacts?> ReadPredecessorAsync(LicensingDbContext db, Guid account, Guid term,
        CancellationToken ct) => db.Database.SqlQuery<PredecessorTermFacts>($"""
            SELECT pf.basis, pf.time_zone, pf.billing_period AS period, pf.calendar_version, pf.anchor_local,
                pf.period_ordinal AS ordinal, pc.starts_at, pc.ends_at, pc.capacity, pc.mode,
                coalesce((SELECT i.gross FROM public.capacity_increases i WHERE i.account_id = pc.account_id
                    AND i.term_id = pc.term_id AND i.state = 'Applied'
                    ORDER BY i.target_revision DESC LIMIT 1), pf.price_paise) AS price_paise,
                (SELECT d.new_access_ends_at FROM public.applied_refund_decisions d WHERE d.account_id = pc.account_id
                    AND d.term_id = pc.term_id AND d.term_revision IS NOT NULL
                    ORDER BY d.term_revision DESC LIMIT 1) AS refund_access_ends_at,
                (SELECT i.capacity FROM public.capacity_increases i WHERE i.account_id = pc.account_id
                    AND i.term_id = pc.term_id AND i.state = 'Applied' ORDER BY i.target_revision DESC LIMIT 1) AS increased_capacity,
                (SELECT count(*)::int FROM public.scheduled_capacity_reductions r WHERE r.account_id = pc.account_id
                    AND r.term_id = pc.term_id AND r.state IN ('Funded', 'Applying', 'NeedsResolution')) AS open_reductions,
                (SELECT count(*)::int FROM public.scheduled_capacity_reductions r WHERE r.account_id = pc.account_id
                    AND r.term_id = pc.term_id AND r.state = 'NeedsReview') AS review_reductions,
                (SELECT count(*)::int FROM public.scheduled_capacity_reductions r WHERE r.account_id = pc.account_id
                    AND r.term_id = pc.term_id AND r.state = 'NeedsReview'
                    AND NOT public.reduction_review_settled(r.account_id, r.schedule_id)) AS unsettled_review_reductions,
                (SELECT count(*)::int FROM public.shop_affiliations a
                    WHERE a.account_id = pc.account_id AND a.term_id = pc.term_id) AS affiliated_shops,
                (SELECT count(*)::int FROM public.payment_fulfilment_shops p
                    WHERE p.account_id = pc.account_id AND p.term_id = pc.term_id) AS linked_shops
            FROM public.subscription_term_facts pf
            JOIN public.subscription_coverage_terms pc ON pc.account_id = pf.account_id AND pc.term_id = pf.term_id
            WHERE pf.account_id = {account} AND pf.term_id = {term}
            """).SingleOrDefaultAsync(ct);
}
