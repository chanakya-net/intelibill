namespace Intelibill.Licensing.Infrastructure.Restrictions;

/// <summary>Signed shop receipts within each retained close/reopen cycle, shared by both provider reads.</summary>
internal static class ClosureReceiptSql
{
    internal const string States = """
            CASE WHEN closed_receipt.shop_revision IS NOT NULL THEN 'Applied'
                WHEN r.id IS NOT NULL THEN 'Superseded'
                WHEN closure_delivery.status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'
                ELSE 'Pending' END AS closure_propagation,
            closed.shop_revision AS closure_revision, closed_receipt.shop_revision AS applied_closure_revision,
            closed_receipt.applied_at AS closure_acknowledged_at, r.id AS reopening_id, r.reopened_at,
            reopening_receipt.applied_at AS reopening_acknowledged_at,
            CASE WHEN reopening_receipt.shop_revision IS NOT NULL THEN 'Acknowledged'
                WHEN latest.closure_revision > reopened.shop_revision THEN 'Superseded'
                WHEN reopening_delivery.status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview'
                ELSE 'Pending' END AS reopening_propagation
        """;

    internal const string Sources = """
        FROM public.operational_closures c
        JOIN public.operational_closure_targets t ON t.closure_id = c.id AND t.account_id = c.account_id
        LEFT JOIN public.operational_closure_reopenings r ON r.closure_id = t.closure_id AND r.shop_id = t.shop_id
        LEFT JOIN public.entitlement_snapshots closed ON closed.event_id = t.event_id
        LEFT JOIN public.entitlement_snapshots reopened ON reopened.event_id = r.event_id
        LEFT JOIN public.entitlement_outbox closure_delivery ON closure_delivery.event_id = closed.event_id
        LEFT JOIN public.entitlement_outbox reopening_delivery ON reopening_delivery.event_id = reopened.event_id
        LEFT JOIN public.entitlement_shop_heads h ON h.account_id = c.account_id AND h.shop_id = t.shop_id
        LEFT JOIN public.entitlement_snapshots latest ON latest.shop_id = h.shop_id AND latest.shop_revision = h.revision
            AND latest.account_id = t.account_id AND latest.affiliation_request_id = t.affiliation_request_id
        LEFT JOIN LATERAL (
            SELECT s.shop_revision, s.applied_at
            FROM public.applied_entitlement_shop_receipts s
            WHERE s.shop_id = t.shop_id AND s.account_id = t.account_id
                AND s.affiliation_request_id = t.affiliation_request_id AND s.shop_revision >= closed.shop_revision
                AND s.shop_revision < coalesce(reopened.shop_revision, 9223372036854775807)
            ORDER BY s.shop_revision DESC LIMIT 1
        ) closed_receipt ON true
        LEFT JOIN LATERAL (
            SELECT s.shop_revision, s.applied_at FROM public.applied_entitlement_shop_receipts s
            WHERE s.shop_id = t.shop_id AND s.account_id = t.account_id
                AND s.affiliation_request_id = t.affiliation_request_id AND s.closure_revision = reopened.shop_revision
            ORDER BY s.shop_revision DESC LIMIT 1
        ) reopening_receipt ON true
        """;
}
