using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class BillingMoneyReporting
{
    /// <summary>
    /// One row per verified receipt, refund request and accepted unpaid order in <c>[p_from, p_to)</c>, each judged
    /// only on evidence recorded before <c>p_to</c> and at or before the frozen <c>p_cutoff</c>. Histories are folded
    /// set-wise in append order. Callable only from the report entry point, whose call switches the owner-only source
    /// policies on.
    /// </summary>
    private static void AddFactRows(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($"""
            CREATE FUNCTION public.billing_money_fact_rows(p_account uuid, p_currency text, p_from timestamp with time zone,
                p_to timestamp with time zone, p_cutoff timestamp with time zone)
                RETURNS TABLE(fact_kind text, fact_id uuid, account_id uuid, order_id uuid, event_at timestamp with time zone,
                    status text, amount_paise bigint, currency text, source text, provenance_at timestamp with time zone,
                    provenance_basis text, order_kind text, expires_at timestamp with time zone, shop_count integer)
                LANGUAGE sql STABLE SET search_path TO pg_catalog
            AS $$
                WITH {RefundFold}, {OrderFold}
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
                        WHEN f.latest IS NOT NULL AND f.latest <> 'Reserved' THEN f.latest
                        WHEN f.sent THEN 'Unknown' WHEN f.decided_at IS NOT NULL THEN 'Reserved' ELSE 'Requested' END,
                    coalesce(f.approved_paise, f.requested_paise), f.currency, NULL, coalesce(f.decided_at, f.requested_at),
                    CASE WHEN f.decided_at IS NULL THEN 'RequestedAmount' ELSE 'ApprovedAmount' END, NULL, NULL, NULL
                FROM refunds f
                WHERE coalesce(f.confirmed_at, f.requested_at) >= p_from
                UNION ALL
                SELECT 'Order', d.order_id, d.account_id, d.order_id, d.accepted_at,
                    CASE WHEN coalesce(h.failed, false) THEN 'Failed'
                        WHEN h.claimed > coalesce(h.resumed, 0) THEN 'VerificationPending'
                        WHEN coalesce(h.started AND NOT h.session AND h.resumed IS NULL, false) THEN 'VerificationPending'
                        WHEN d.payable_until <= least(p_cutoff, p_to) THEN 'Expired' ELSE 'Open' END,
                    d.amount_paise, p_currency, NULL, d.payable_until, 'FrozenFullPrice', d.kind, d.payable_until, d.shop_count
                FROM orders d
                LEFT JOIN order_history h ON h.account_id = d.account_id AND h.order_id = d.order_id
            $$;
            REVOKE ALL ON FUNCTION public.billing_money_fact_rows(uuid, text, timestamp with time zone,
                timestamp with time zone, timestamp with time zone) FROM PUBLIC;
            """);

    /// <summary>
    /// A refund books its approved amount once, at the first independently read <c>Confirmed</c> observation in
    /// append order; a later or backdated read cannot move it. Otherwise failure is retained, then the latest read,
    /// then a durable dispatch marker without a conclusive read is unknown, never "approved, not yet sent".
    /// </summary>
    private const string RefundFold = """
        requests AS (
            SELECT r.refund_request_id, r.account_id, r.order_id, r.requested_at, r.amount_paise AS requested_paise,
                r.currency, a.amount_paise AS approved_paise, a.decided_at, t.reservation_id
            FROM public.refund_requests r
            LEFT JOIN public.refund_approvals a ON a.account_id = r.account_id
                AND a.refund_request_id = r.refund_request_id AND a.decided_at < p_to AND a.decided_at <= p_cutoff
            LEFT JOIN public.refund_attempts t ON t.reservation_id = a.reservation_id
                AND t.account_id = a.account_id AND t.approval_id = a.approval_id
            WHERE (p_account IS NULL OR r.account_id = p_account) AND r.currency = p_currency
              AND r.requested_at < p_to AND r.requested_at <= p_cutoff
        ), booked AS (
            SELECT DISTINCT ON (o.reservation_id) o.reservation_id, o.observed_at
            FROM public.refund_observations o JOIN requests q ON q.reservation_id = o.reservation_id
            WHERE o.outcome = 'Confirmed' AND o.reason = 'OriginalProviderRead'
            ORDER BY o.reservation_id, o.observation_id
        ), seen AS (
            SELECT o.reservation_id, bool_or(o.outcome = 'Failed') AS failed,
                (array_agg(o.outcome ORDER BY o.observation_id DESC))[1] AS latest
            FROM public.refund_observations o JOIN requests q ON q.reservation_id = o.reservation_id
            WHERE o.outcome <> 'Confirmed' AND o.observed_at < p_to AND o.observed_at <= p_cutoff
            GROUP BY o.reservation_id
        ), refunds AS (
            SELECT q.*, CASE WHEN b.observed_at < p_to AND b.observed_at <= p_cutoff THEN b.observed_at END AS confirmed_at,
                coalesce(s.failed, false) AS failed, s.latest, d.reservation_id IS NOT NULL AS sent
            FROM requests q
            LEFT JOIN booked b ON b.reservation_id = q.reservation_id
            LEFT JOIN seen s ON s.reservation_id = q.reservation_id
            LEFT JOIN public.refund_sends d ON d.reservation_id = q.reservation_id
                AND d.started_at < p_to AND d.started_at <= p_cutoff
        )
        """;

    /// <summary>
    /// Accepted orders with no verified payment yet, payable until the quote expires or its frozen renewal-grace or
    /// capacity window closes, whichever is first. The attempt history is folded as of the boundary: a definitive
    /// failure is terminal, an outstanding claim or a started attempt without a provider session is unresolved, and
    /// a provider-proven resume makes the order payable again.
    /// </summary>
    private const string OrderFold = """
        orders AS (
            SELECT o.order_id, o.account_id, c.accepted_at, o.amount_paise, o.shop_count,
                CASE WHEN o.term_id IS NULL THEN 'Purchase'
                    WHEN o.snapshot->>'startRule' = 'CapacityIncrease' THEN 'CapacityIncrease' ELSE 'Renewal' END AS kind,
                least(o.expires_at, CASE
                    WHEN o.term_id IS NOT NULL AND o.snapshot->>'startRule' = 'CapacityIncrease'
                        THEN (o.snapshot->>'previewEndsAt')::timestamptz
                    WHEN o.term_id IS NOT NULL AND o.snapshot->>'startRule' = 'PriorPaidThrough'
                        THEN (o.snapshot->>'previewStartsAt')::timestamptz + interval '168 hours'
                    ELSE 'infinity'::timestamptz END) AS payable_until
            FROM public.checkout_order_acceptances c
            JOIN public.checkout_orders o ON o.account_id = c.account_id AND o.order_id = c.order_id
            WHERE (p_account IS NULL OR c.account_id = p_account) AND coalesce(o.snapshot->>'currency', 'INR') = p_currency
              AND c.accepted_at >= p_from AND c.accepted_at < p_to AND c.accepted_at <= p_cutoff
              AND NOT EXISTS (SELECT FROM public.verified_payments v WHERE v.account_id = o.account_id
                  AND v.order_id = o.order_id AND v.verified_at < p_to AND v.verified_at <= p_cutoff)
              AND NOT EXISTS (SELECT FROM public.manual_payment_receipts m WHERE m.account_id = o.account_id
                  AND m.order_id = o.order_id AND m.verified_at < p_to AND m.verified_at <= p_cutoff)
        ), order_history AS (
            SELECT e.account_id, e.order_id, bool_or(e.kind = 'AttemptStarted') AS started,
                bool_or(e.kind = 'SessionRecorded') AS session, bool_or(e.kind = 'CheckoutFailed') AS failed,
                max(e.sequence) FILTER (WHERE e.kind = 'VerificationRequested') AS claimed,
                max(e.sequence) FILTER (WHERE e.kind = 'ResumeConfirmed') AS resumed
            FROM public.payment_events e JOIN orders d ON d.account_id = e.account_id AND d.order_id = e.order_id
            WHERE e.recorded_at < p_to AND e.recorded_at <= p_cutoff
            GROUP BY e.account_id, e.order_id
        )
        """;
}
