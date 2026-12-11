using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal sealed partial class AccessReportingReader
{
    private sealed record ReceiptRow(Guid DecisionId, Guid ShopId, Guid AffiliationId, string State, DateTimeOffset? AppliedAt);

    // An annotation never participates in the immutable cursor. Only read proofs for returned decisions.
    private async Task<ILookup<Guid, DecisionReceiptV1>> ReadDecisionReceiptsAsync(
        TimelineQuery query,
        IEnumerable<TimelineRow> page,
        CancellationToken ct)
    {
        var families = page.ToLookup(row => row.Family, row => row.SourceId);
        List<ReceiptRow> receipts = [];
        if (families.Contains("Closure"))
        {
            // Raw SQL reason: Dynamic SQL: fixed internal statement text preserves the existing PostgreSQL protocol; no request
            // SQL is accepted.
            receipts.AddRange(await db.Database.SqlQueryRaw<ReceiptRow>(ClosurePage, query.Account, families["Closure"].ToArray(),
                (object?)query.Shop ?? DBNull.Value).ToArrayAsync(ct));
        }

        if (families.Contains("Restriction"))
        {
            // Raw SQL reason: Dynamic SQL: fixed internal statement text preserves the existing PostgreSQL protocol; no request
            // SQL is accepted.
            receipts.AddRange(await db.Database.SqlQueryRaw<ReceiptRow>(RestrictionPage, query.Account, families["Restriction"].ToArray(),
                (object?)query.Shop ?? DBNull.Value).ToArrayAsync(ct));
        }

        return receipts.OrderBy(row => row.ShopId).ThenBy(row => row.AffiliationId)
            .ToLookup(row => row.DecisionId, row => new DecisionReceiptV1(row.ShopId, row.AffiliationId, row.State, row.AppliedAt));
    }

    private const string ClosurePage = """
        WITH cycles AS (
            SELECT c.id AS closed_id, t.shop_id, t.affiliation_request_id AS affiliation_id,
        """ + ClosureReceiptSql.States + " " + ClosureReceiptSql.Sources + """

            WHERE c.account_id = {0} AND (c.id = ANY({1}) OR r.id = ANY({1}))
                AND ({2}::uuid IS NULL OR t.shop_id = {2})
        )
        SELECT closed_id AS decision_id, shop_id, affiliation_id, closure_propagation AS state, closure_acknowledged_at AS applied_at
        FROM cycles WHERE closed_id = ANY({1})
        UNION ALL
        SELECT reopening_id, shop_id, affiliation_id, reopening_propagation, reopening_acknowledged_at
        FROM cycles WHERE reopening_id = ANY({1})
        """;

    // Follow the original signed affiliation and both revision floors. A later receipt can prove application
    // only while its signed restriction (or release marker) still represents this particular decision.
    private const string RestrictionPage = """
        WITH decisions AS (
            SELECT r.id AS decision_id, r.account_id, r.shop_id AS scope_shop, r.mode, r.effective_at, r.customer_explanation,
                r.version, l.prior_revision, false AS release
            FROM public.operational_restrictions r
            LEFT JOIN public.operational_restriction_releases l ON l.restriction_id = r.id
            WHERE r.account_id = {0} AND r.id = ANY({1})
            UNION ALL
            SELECT l.id, r.account_id, r.shop_id, r.mode, r.effective_at, r.customer_explanation, r.version, l.prior_revision, true
            FROM public.operational_restriction_releases l JOIN public.operational_restrictions r ON r.id = l.restriction_id
            WHERE l.account_id = {0} AND l.id = ANY({1})
        ), publications AS (
            SELECT restriction_id AS decision_id, event_id FROM public.operational_restriction_deliveries
            WHERE account_id = {0} AND restriction_id = ANY({1})
            UNION ALL SELECT release_id, event_id FROM public.operational_restriction_release_deliveries
            WHERE account_id = {0} AND release_id = ANY({1})
        ), targets AS (
            SELECT p.decision_id, s.shop_id, s.affiliation_request_id, s.account_revision, s.shop_revision, s.event_id
            FROM publications p JOIN public.entitlement_snapshots s USING (event_id)
            UNION ALL
            SELECT d.decision_id, a.shop_id, a.request_id, 0, 0, NULL
            FROM decisions d JOIN public.current_shop_affiliations a ON a.account_id = d.account_id
            WHERE d.scope_shop IS NULL AND NOT d.release AND d.prior_revision IS NULL
                AND NOT EXISTS (SELECT FROM publications p JOIN public.entitlement_snapshots s USING (event_id)
                    WHERE p.decision_id = d.decision_id AND s.affiliation_request_id = a.request_id)
        )
        SELECT d.decision_id, t.shop_id, t.affiliation_request_id AS affiliation_id,
            CASE WHEN confirmed.applied_at IS NOT NULL THEN 'Acknowledged'
                WHEN NOT d.release AND d.prior_revision IS NOT NULL THEN 'Superseded'
                WHEN delivery.status IN ('NeedsReview', 'DeadLetter') THEN 'NeedsReview' ELSE 'Pending' END AS state,
            confirmed.applied_at
        FROM decisions d JOIN targets t USING (decision_id)
        LEFT JOIN public.entitlement_outbox delivery ON delivery.event_id = t.event_id
        LEFT JOIN LATERAL (
            SELECT (ack.body->>'appliedAt')::timestamptz AS applied_at
            FROM public.entitlement_snapshots s
            JOIN public.entitlement_messages m USING (event_id)
            JOIN public.entitlement_merchant_inbox i ON i.event_id = s.event_id AND i.kind = 'Acknowledgement'
                AND i.account_id = s.account_id
            CROSS JOIN LATERAL (SELECT convert_from(i.payload, 'UTF8')::jsonb AS body) ack
            CROSS JOIN LATERAL (SELECT convert_from(m.payload, 'UTF8')::jsonb ->
                (CASE WHEN d.scope_shop IS NULL THEN 'account' ELSE 'shop' END) AS scope,
                CASE WHEN d.scope_shop IS NULL THEN s.account_revision ELSE s.shop_revision END AS revision) wire
            WHERE s.account_id = d.account_id AND s.shop_id = t.shop_id AND s.affiliation_request_id = t.affiliation_request_id
                AND s.account_revision >= t.account_revision AND s.shop_revision >= t.shop_revision
                AND ack.body->>'disposition' = 'Applied'
                AND wire.revision = CASE WHEN d.scope_shop IS NULL THEN (ack.body->>'appliedAccountRevision')::bigint
                    ELSE (ack.body->>'appliedShopRevision')::bigint END
                AND CASE WHEN d.release THEN coalesce((wire.scope->>'releasedRevision')::bigint,
                        (wire.scope->>'previousReleaseRevision')::bigint) >= d.prior_revision
                    ELSE wire.scope->'suspension'->>'mode' = d.mode
                        AND (wire.scope->'suspension'->>'effectiveAt')::timestamptz = d.effective_at
                        AND wire.scope->'suspension'->>'customerExplanation' = d.customer_explanation
                        AND (d.prior_revision IS NULL OR wire.revision <= d.prior_revision)
                        AND NOT EXISTS (SELECT FROM public.operational_restrictions prior
                            JOIN public.operational_restriction_releases l ON l.restriction_id = prior.id
                            WHERE prior.account_id = d.account_id AND prior.shop_id IS NOT DISTINCT FROM d.scope_shop
                                AND prior.version < d.version AND wire.revision <= l.prior_revision + 1) END
            ORDER BY applied_at LIMIT 1
        ) confirmed ON true
        WHERE {2}::uuid IS NULL OR t.shop_id = {2}
        """;
}
