using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class FinanceAttention
{
    /// <summary>
    /// Current unresolved finance attention items across P03/P06 evidence. Callable only from
    /// <c>finance_attention_facts</c>, whose call validates the live Billing session and toggles the owner-only
    /// source policies on for that call alone.
    /// </summary>
    private static void AddFactRows(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($"""
            CREATE FUNCTION public.finance_attention_fact_rows(
                p_account uuid,
                p_kind text,
                p_evaluated_at timestamp with time zone,
                p_policy_status text,
                p_invoice_target interval)
                RETURNS TABLE(
                    item_kind text,
                    item_id uuid,
                    account_id uuid,
                    order_id uuid,
                    attempt_id uuid,
                    case_id uuid,
                    refund_request_id uuid,
                    source_at timestamp with time zone,
                    due_at timestamp with time zone,
                    status text,
                    detail text,
                    amount_paise bigint,
                    currency text)
                LANGUAGE sql STABLE SET search_path TO pg_catalog
            AS $$
                WITH {UnknownCaptureFold},
                {UnmatchedMoneyFold},
                {RefundAttentionFold},
                {MissingInvoiceFold}
                SELECT
                    'UnknownCapture'::text,
                    u.attempt_id,
                    u.account_id,
                    u.order_id,
                    u.attempt_id,
                    NULL::uuid,
                    NULL::uuid,
                    u.source_at,
                    NULL::timestamptz,
                    u.status,
                    u.detail,
                    u.amount_paise,
                    u.currency
                FROM unknown_captures u
                WHERE p_kind IS NULL OR p_kind = 'UnknownCapture'
                UNION ALL
                SELECT
                    'UnmatchedMoney'::text,
                    m.case_id,
                    m.account_id,
                    m.order_id,
                    m.attempt_id,
                    m.case_id,
                    NULL::uuid,
                    m.observed_at,
                    NULL::timestamptz,
                    m.status,
                    m.classification,
                    m.observed_amount_paise,
                    m.observed_currency
                FROM unmatched_cases m
                WHERE p_kind IS NULL OR p_kind = 'UnmatchedMoney'
                UNION ALL
                SELECT
                    'RefundAttention'::text,
                    r.refund_request_id,
                    r.account_id,
                    r.order_id,
                    r.attempt_id,
                    NULL::uuid,
                    r.refund_request_id,
                    r.source_at,
                    NULL::timestamptz,
                    r.status,
                    r.detail,
                    r.amount_paise,
                    r.currency
                FROM refund_attention r
                WHERE p_kind IS NULL OR p_kind = 'RefundAttention'
                UNION ALL
                SELECT
                    'MissingInvoice'::text,
                    i.order_id,
                    i.account_id,
                    i.order_id,
                    NULL::uuid,
                    NULL::uuid,
                    NULL::uuid,
                    i.first_issued_at,
                    i.due_at,
                    i.status,
                    NULL::text,
                    i.amount_paise,
                    i.currency
                FROM missing_invoices i
                WHERE p_kind IS NULL OR p_kind = 'MissingInvoice'
            $$;
            REVOKE ALL ON FUNCTION public.finance_attention_fact_rows(
                uuid,
                text,
                timestamp with time zone,
                text,
                interval) FROM PUBLIC;
            """);

    /// <summary>
    /// Original attempts without verified payment or definitive failure that either lack a recorded session, have an
    /// outstanding verification claim after their last proven resume, or have an unresolved routing failure.
    /// </summary>
    private const string UnknownCaptureFold = """
        attempt_events AS (
            SELECT
                e.attempt_id,
                bool_or(e.kind = 'CheckoutFailed') AS failed,
                max(e.sequence) FILTER (WHERE e.kind = 'VerificationRequested') AS claim_seq,
                max(e.recorded_at) FILTER (WHERE e.kind = 'VerificationRequested') AS claim_at,
                max(e.sequence) FILTER (WHERE e.kind = 'ResumeConfirmed') AS resume_seq
            FROM public.payment_events e
            WHERE (p_kind IS NULL OR p_kind = 'UnknownCapture')
              AND (p_account IS NULL OR e.account_id = p_account)
            GROUP BY e.attempt_id
        ),
        unknown_captures AS (
            SELECT
                a.attempt_id,
                a.account_id,
                a.order_id,
                a.amount_paise,
                a.currency,
                CASE
                    WHEN rt.kind = 'Unavailable' THEN 'RoutingUnavailable'
                    WHEN s.attempt_id IS NULL THEN 'SessionUnknown'
                    ELSE 'VerificationPending'
                END AS status,
                CASE
                    WHEN rt.kind = 'Unavailable' THEN rt.reason
                    ELSE NULL::text
                END AS detail,
                CASE
                    WHEN rt.kind = 'Unavailable' THEN rt.recorded_at
                    WHEN coalesce(ev.claim_seq, 0) > coalesce(ev.resume_seq, 0) THEN ev.claim_at
                    ELSE a.created_at
                END AS source_at
            FROM public.payment_attempts a
            LEFT JOIN public.payment_attempt_sessions s
                ON s.account_id = a.account_id AND s.attempt_id = a.attempt_id
            LEFT JOIN attempt_events ev ON ev.attempt_id = a.attempt_id
            LEFT JOIN LATERAL (
                SELECT r.kind, r.reason, r.recorded_at
                FROM public.payment_routing_events r
                WHERE r.attempt_id = a.attempt_id
                ORDER BY r.sequence DESC
                LIMIT 1
            ) rt ON true
            WHERE (p_kind IS NULL OR p_kind = 'UnknownCapture')
              AND (p_account IS NULL OR a.account_id = p_account)
              AND NOT coalesce(ev.failed, false)
              AND NOT EXISTS (
                  SELECT FROM public.verified_payments v
                  WHERE v.attempt_id = a.attempt_id
              )
              AND (
                  rt.kind = 'Unavailable'
                  OR (s.attempt_id IS NULL AND coalesce(ev.resume_seq, 0) = 0)
                  OR coalesce(ev.claim_seq, 0) > coalesce(ev.resume_seq, 0)
              )
        )
        """;

    /// <summary>
    /// Unresolved P03 unmatched-money cases and outstanding refund referrals. Terminal P03 decisions, exact
    /// same-payment fulfilment, and confirmed P06 refunds bound to the exact verified payment clear their own case.
    /// </summary>
    private const string UnmatchedMoneyFold = """
        unmatched_cases AS (
            SELECT
                c.case_id,
                c.account_id,
                c.order_id,
                c.attempt_id,
                c.observed_at,
                c.observed_amount_paise,
                c.observed_currency,
                c.classification,
                CASE
                    WHEN d.disposition = 'RefundReviewPending' THEN 'RefundReviewPending'
                    ELSE 'NeedsReview'
                END AS status
            FROM public.unmatched_payments c
            LEFT JOIN public.payment_review_decisions d
                ON d.account_id = c.account_id AND d.case_id = c.case_id
            WHERE (p_kind IS NULL OR p_kind = 'UnmatchedMoney')
              AND (p_account IS NULL OR c.account_id = p_account)
              AND coalesce(d.disposition, '') NOT IN ('NoAccessDecisionRecorded', 'AcceptedTermsRecovered')
              AND NOT (
                  d.case_id IS NULL
                  AND (
                      (
                          c.attempt_id IS NOT NULL
                          AND EXISTS (
                              SELECT FROM public.verified_payments v
                              WHERE v.account_id = c.account_id
                                AND v.order_id = c.order_id
                                AND v.attempt_id = c.attempt_id
                                AND v.provider_id = c.provider_id
                                AND v.provider_account_id = c.receiving_account_id
                                AND v.environment = c.environment
                                AND v.provider_payment_reference = c.provider_payment_reference
                          )
                          AND (
                              EXISTS (
                                  SELECT FROM public.payment_fulfilments pf
                                  WHERE pf.account_id = c.account_id
                                    AND pf.order_id = c.order_id
                                    AND pf.attempt_id = c.attempt_id
                              )
                              OR EXISTS (
                                  SELECT FROM public.capacity_increases ci
                                  WHERE ci.account_id = c.account_id
                                    AND ci.order_id = c.order_id
                                    AND ci.attempt_id = c.attempt_id
                                    AND ci.state = 'Applied'
                              )
                              OR EXISTS (
                                  SELECT FROM public.scheduled_capacity_reductions sr
                                  WHERE sr.account_id = c.account_id
                                    AND sr.order_id = c.order_id
                                    AND sr.attempt_id = c.attempt_id
                                    AND sr.state IN ('Funded', 'Applying', 'Applied')
                              )
                          )
                      )
                      OR (
                          c.manual_receipt_id IS NOT NULL
                          AND (
                              EXISTS (
                                  SELECT FROM public.payment_fulfilments pf
                                  WHERE pf.account_id = c.account_id
                                    AND pf.order_id = c.order_id
                                    AND pf.manual_receipt_id = c.manual_receipt_id
                              )
                              OR EXISTS (
                                  SELECT FROM public.capacity_increases ci
                                  WHERE ci.account_id = c.account_id
                                    AND ci.order_id = c.order_id
                                    AND ci.receipt_id = c.manual_receipt_id
                                    AND ci.state = 'Applied'
                              )
                              OR EXISTS (
                                  SELECT FROM public.scheduled_capacity_reductions sr
                                  WHERE sr.account_id = c.account_id
                                    AND sr.order_id = c.order_id
                                    AND sr.receipt_id = c.manual_receipt_id
                                    AND sr.state IN ('Funded', 'Applying', 'Applied')
                              )
                          )
                      )
                  )
              )
              AND NOT (
                  d.disposition = 'RefundReviewPending'
                  AND c.attempt_id IS NOT NULL
                  AND EXISTS (
                      SELECT FROM public.verified_payments v
                      WHERE v.account_id = c.account_id
                        AND v.order_id = c.order_id
                        AND v.attempt_id = c.attempt_id
                        AND v.provider_id = c.provider_id
                        AND v.provider_account_id = c.receiving_account_id
                        AND v.environment = c.environment
                        AND v.provider_payment_reference = c.provider_payment_reference
                  )
                  AND EXISTS (
                      SELECT FROM public.refund_approvals ra
                      JOIN public.refund_work rw ON rw.reservation_id = ra.reservation_id
                      WHERE ra.account_id = c.account_id
                        AND ra.order_id = c.order_id
                        AND ra.attempt_id = c.attempt_id
                        AND rw.state = 'Confirmed'
                  )
              )
        )
        """;

    /// <summary>
    /// Unknown refund dispatches (including durable sends before the first observation) and confirmed provider
    /// failures, mapped through the reservation back to the original refund request. Confirmed outcomes drop out.
    /// </summary>
    private const string RefundAttentionFold = """
        refund_attention AS (
            SELECT
                t.refund_request_id,
                t.account_id,
                t.order_id,
                t.attempt_id,
                t.amount_paise,
                t.currency,
                CASE
                    WHEN w.state = 'Failed' THEN 'Failed'
                    ELSE 'Unknown'
                END AS status,
                w.reason AS detail,
                coalesce(w.last_check, s.started_at, a.decided_at) AS source_at
            FROM public.refund_work w
            JOIN public.refund_attempts t ON t.reservation_id = w.reservation_id
            JOIN public.refund_approvals a ON a.reservation_id = w.reservation_id
            LEFT JOIN public.refund_sends s ON s.reservation_id = w.reservation_id
            WHERE (p_kind IS NULL OR p_kind = 'RefundAttention')
              AND (p_account IS NULL OR t.account_id = p_account)
              AND (
                  w.state IN ('Unknown', 'Failed')
                  OR (w.state = 'Reserved' AND s.reservation_id IS NOT NULL)
              )
        )
        """;

    /// <summary>
    /// Verified online or manual payments grouped once per order by earliest confirmation issuance time, excluding any
    /// order that already has a committed AccountingInvoice version (original or superseded).
    /// </summary>
    private const string MissingInvoiceFold = """
        missing_invoices AS (
            SELECT
                pc.account_id,
                pc.order_id,
                min(pc.issued_at) AS first_issued_at,
                o.amount_paise,
                coalesce(o.snapshot->>'currency', 'INR') AS currency,
                CASE
                    WHEN p_policy_status = 'Configured' AND p_invoice_target IS NOT NULL
                        THEN min(pc.issued_at) + p_invoice_target
                    ELSE NULL::timestamptz
                END AS due_at,
                CASE
                    WHEN p_policy_status = 'Configured' AND p_invoice_target IS NOT NULL
                        THEN CASE
                            WHEN p_evaluated_at >= min(pc.issued_at) + p_invoice_target THEN 'Due'
                            ELSE 'WithinTarget'
                        END
                    WHEN p_policy_status = 'Invalid' THEN 'TargetInvalid'
                    ELSE 'TargetNotConfigured'
                END AS status
            FROM public.payment_confirmations pc
            JOIN public.checkout_orders o
                ON o.account_id = pc.account_id AND o.order_id = pc.order_id
            WHERE (p_kind IS NULL OR p_kind = 'MissingInvoice')
              AND (p_account IS NULL OR pc.account_id = p_account)
              AND NOT EXISTS (
                  SELECT FROM public.billing_document_versions d
                  WHERE d.account_id = pc.account_id
                    AND d.order_id = pc.order_id
                    AND d.kind = 'AccountingInvoice'
              )
            GROUP BY pc.account_id, pc.order_id, o.amount_paise, coalesce(o.snapshot->>'currency', 'INR')
        )
        """;
}
