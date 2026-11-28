using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class BillingMoneyReporting
{
    /// <summary>
    /// One row per verified receipt, refund request and accepted unpaid order in <c>[p_from, p_to)</c>, each judged
    /// only on evidence recorded before <c>p_to</c> and at or before the frozen <c>p_cutoff</c>. A refund books its
    /// approved amount once, at its first independently read <c>Confirmed</c> observation; later reads cannot move it.
    /// Callable only from the report entry points, whose call switches the owner-only source policies on.
    /// </summary>
    private static void AddFactRows(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.billing_money_fact_rows(p_account uuid, p_currency text, p_from timestamp with time zone,
                p_to timestamp with time zone, p_cutoff timestamp with time zone)
                RETURNS TABLE(fact_kind text, fact_id uuid, account_id uuid, order_id uuid, event_at timestamp with time zone,
                    status text, amount_paise bigint, currency text, source text, provenance_at timestamp with time zone,
                    provenance_basis text, order_kind text, expires_at timestamp with time zone, shop_count integer)
                LANGUAGE sql STABLE SET search_path TO pg_catalog
            AS $$
                WITH refunds AS (
                    SELECT r.refund_request_id, r.account_id, r.order_id, r.requested_at, r.amount_paise AS requested_paise,
                        r.currency, a.amount_paise AS approved_paise, a.decided_at, seen.confirmed_at, seen.failed, seen.latest
                    FROM public.refund_requests r
                    LEFT JOIN public.refund_approvals a ON a.account_id = r.account_id
                        AND a.refund_request_id = r.refund_request_id AND a.decided_at < p_to AND a.decided_at <= p_cutoff
                    LEFT JOIN public.refund_attempts t ON t.reservation_id = a.reservation_id
                        AND t.account_id = a.account_id AND t.approval_id = a.approval_id
                    LEFT JOIN LATERAL (
                        SELECT min(o.observed_at) FILTER (WHERE o.outcome = 'Confirmed') AS confirmed_at,
                            bool_or(o.outcome = 'Failed') AS failed,
                            (array_agg(o.outcome ORDER BY o.observation_id DESC))[1] AS latest
                        FROM public.refund_observations o
                        WHERE o.reservation_id = t.reservation_id AND o.observed_at < p_to AND o.observed_at <= p_cutoff
                    ) seen ON t.reservation_id IS NOT NULL
                    WHERE (p_account IS NULL OR r.account_id = p_account) AND r.currency = p_currency
                      AND r.requested_at < p_to AND r.requested_at <= p_cutoff
                ), orders AS (
                    SELECT o.order_id, o.account_id, c.accepted_at, o.amount_paise, o.expires_at, o.shop_count,
                        CASE WHEN o.term_id IS NULL THEN 'Purchase'
                            WHEN o.snapshot->>'startRule' = 'CapacityIncrease' THEN 'CapacityIncrease' ELSE 'Renewal' END AS kind,
                        (SELECT e.kind FROM public.payment_events e
                            WHERE e.account_id = o.account_id AND e.order_id = o.order_id
                              AND e.recorded_at < p_to AND e.recorded_at <= p_cutoff
                            ORDER BY e.sequence DESC LIMIT 1) AS latest_event
                    FROM public.checkout_order_acceptances c
                    JOIN public.checkout_orders o ON o.account_id = c.account_id AND o.order_id = c.order_id
                    WHERE (p_account IS NULL OR c.account_id = p_account) AND coalesce(o.snapshot->>'currency', 'INR') = p_currency
                      AND c.accepted_at >= p_from AND c.accepted_at < p_to AND c.accepted_at <= p_cutoff
                      AND NOT EXISTS (SELECT FROM public.verified_payments v WHERE v.account_id = o.account_id
                          AND v.order_id = o.order_id AND v.verified_at < p_to AND v.verified_at <= p_cutoff)
                      AND NOT EXISTS (SELECT FROM public.manual_payment_receipts m WHERE m.account_id = o.account_id
                          AND m.order_id = o.order_id AND m.verified_at < p_to AND m.verified_at <= p_cutoff)
                )
                SELECT 'Receipt', v.attempt_id, v.account_id, v.order_id, v.verified_at, 'Verified', v.amount_paise, v.currency,
                    'Provider', v.captured_at, v.capture_time_basis, NULL::text, NULL::timestamptz, o.shop_count
                FROM public.verified_payments v
                JOIN public.checkout_orders o ON o.account_id = v.account_id AND o.order_id = v.order_id
                WHERE (p_account IS NULL OR v.account_id = p_account) AND v.currency = p_currency
                  AND v.verified_at >= p_from AND v.verified_at < p_to AND v.verified_at <= p_cutoff
                UNION ALL
                SELECT 'Receipt', m.receipt_id, m.account_id, m.order_id, m.verified_at, 'Verified', m.amount_paise, m.currency,
                    'Manual', m.received_at, 'ManualReceived', NULL, NULL, o.shop_count
                FROM public.manual_payment_receipts m
                JOIN public.checkout_orders o ON o.account_id = m.account_id AND o.order_id = m.order_id
                WHERE (p_account IS NULL OR m.account_id = p_account) AND m.currency = p_currency
                  AND m.verified_at >= p_from AND m.verified_at < p_to AND m.verified_at <= p_cutoff
                UNION ALL
                SELECT 'Refund', f.refund_request_id, f.account_id, f.order_id, coalesce(f.confirmed_at, f.requested_at),
                    CASE WHEN f.confirmed_at IS NOT NULL THEN 'Confirmed' WHEN f.failed THEN 'Failed'
                        WHEN f.latest IS NOT NULL THEN f.latest WHEN f.decided_at IS NOT NULL THEN 'Reserved' ELSE 'Requested' END,
                    coalesce(f.approved_paise, f.requested_paise), f.currency, NULL, coalesce(f.decided_at, f.requested_at),
                    CASE WHEN f.decided_at IS NULL THEN 'RequestedAmount' ELSE 'ApprovedAmount' END, NULL, NULL, NULL
                FROM refunds f
                WHERE coalesce(f.confirmed_at, f.requested_at) >= p_from
                UNION ALL
                SELECT 'Order', d.order_id, d.account_id, d.order_id, d.accepted_at,
                    CASE WHEN d.latest_event IN ('VerificationRequested', 'ResumeConfirmed') THEN 'VerificationPending'
                        WHEN d.expires_at <= least(p_cutoff, p_to) THEN 'Expired' ELSE 'Open' END,
                    d.amount_paise, p_currency, NULL, d.expires_at, 'FrozenFullPrice', d.kind, d.expires_at, d.shop_count
                FROM orders d
            $$;
            REVOKE ALL ON FUNCTION public.billing_money_fact_rows(uuid, text, timestamp with time zone,
                timestamp with time zone, timestamp with time zone) FROM PUBLIC;
            """);
}
