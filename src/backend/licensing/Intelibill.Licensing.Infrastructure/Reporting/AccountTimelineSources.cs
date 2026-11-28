namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// The immutable decision sources, one row per decision. Shop membership comes from each fact's own retained
/// roster or targets, never from the shops on the account now. Only operational and reference columns are read.
/// </summary>
internal static class AccountTimelineSources
{
    // A paid or cancelled term's retained roster: its fulfilment shops and the affiliations it was assigned to.
    private static string TermRoster(string term) => $"""
        ARRAY(SELECT DISTINCT x.shop_id FROM (
            SELECT ps.shop_id FROM public.payment_fulfilment_shops ps WHERE ps.account_id = @account AND ps.term_id = {term}
            UNION SELECT sa.shop_id FROM public.shop_affiliations sa WHERE sa.account_id = @account AND sa.term_id = {term}
        ) x ORDER BY 1)
        """;

    private const string Columns = """
        family, kind, source_id, recorded_at, effective_at, ends_at, previous_ends_at, scope, shop_ids,
        revision_source, revision, term_id, mode, related_id, order_id, price_paise, currency, refund_request_id
        """;

    internal static readonly string Events = $"""
        WITH events ({Columns}) AS (
            SELECT 'Commercial', 'TrialStarted', h.event_id, h.applied_at, h.starts_at, h.ends_at, NULL::timestamptz, 'Shop',
                ARRAY[h.shop_id], 'trial-policy', h.policy_revision::bigint, h.term_id, NULL, NULL::uuid, NULL::uuid,
                NULL::bigint, NULL, NULL::uuid
            FROM public.trial_history h WHERE h.account_id = @account
            UNION ALL
            SELECT 'Commercial', 'TrialExtended', e.extension_id, e.recorded_at, e.recorded_at, e.ends_at, e.previous_ends_at,
                'Shop', ARRAY[e.shop_id], 'trial-extension', e.revision, e.term_id, NULL, NULL, NULL, NULL, NULL, NULL
            FROM public.trial_extensions e WHERE e.account_id = @account
            UNION ALL
            SELECT 'Commercial', 'ComplimentaryGranted', g.grant_id, g.recorded_at, g.starts_at, g.ends_at, NULL, 'Shop',
                ARRAY(SELECT s.shop_id FROM public.complimentary_grant_shops s WHERE s.grant_id = g.grant_id ORDER BY 1),
                'grant', g.granted_version, g.term_id, NULL, NULL, NULL, NULL, NULL, NULL
            FROM public.complimentary_grants g WHERE g.account_id = @account
            UNION ALL
            SELECT 'Commercial', 'PaidTermRecorded', f.term_id, f.recorded_at, t.starts_at, t.ends_at, NULL, 'Shop',
                {TermRoster("f.term_id")}, 'term-id', NULL, f.term_id, NULL, NULL,
                (SELECT pf.order_id FROM public.payment_fulfilments pf WHERE pf.account_id = f.account_id
                    AND pf.term_id = f.term_id ORDER BY pf.fulfilled_at, pf.order_id LIMIT 1), f.price_paise, f.currency, NULL
            FROM public.subscription_term_facts f
            JOIN public.subscription_coverage_terms t ON t.account_id = f.account_id AND t.term_id = f.term_id
            WHERE f.account_id = @account AND f.basis = 'Paid'
            UNION ALL
            SELECT 'Commercial', CASE c.kind WHEN 'ScheduleCancellation' THEN 'CancellationScheduled' ELSE 'CancellationWithdrawn' END,
                c.change_id, c.recorded_at, c.effective_at, NULL, NULL, 'Shop', {TermRoster("c.term_id")},
                'scheduled-change', c.revision, c.term_id, NULL, c.withdraws_change_id, NULL, NULL, NULL, NULL
            FROM public.scheduled_subscription_changes c WHERE c.account_id = @account
            UNION ALL
            SELECT 'Commercial', 'RefundAccessDecided', d.decision_id, d.decided_at, d.effective_at, d.new_access_ends_at,
                d.previous_access_ends_at, 'Shop',
                ARRAY(SELECT DISTINCT (s->>'shopId')::uuid FROM jsonb_array_elements(d.shops) s ORDER BY 1),
                'refund-term', d.term_revision, d.term_id, d.treatment, d.approval_id, NULL, NULL, NULL, d.refund_request_id
            FROM public.refund_access_decisions d WHERE d.account_id = @account
            UNION ALL
            SELECT 'Commercial', 'CoverageHandoff', p.handoff_id, p.recorded_at, p.cutover_at, p.original_ends_at, NULL, 'Shop',
                ARRAY[p.outgoing_shop_id, p.incoming_shop_id], 'handoff', p.generation, p.term_id, NULL, p.courtesy_grant_id,
                NULL, NULL, NULL, NULL
            FROM public.paid_slot_handoffs p WHERE p.account_id = @account
            UNION ALL
            SELECT 'Restriction', 'SuspensionRecorded', r.id, r.recorded_at, r.effective_at, NULL, NULL,
                CASE WHEN r.shop_id IS NULL THEN 'Account' ELSE 'Shop' END,
                CASE WHEN r.shop_id IS NULL THEN ARRAY[]::uuid[] ELSE ARRAY[r.shop_id] END,
                'restriction-scope', r.version, NULL, r.mode, NULL, NULL, NULL, NULL, NULL
            FROM public.operational_restrictions r WHERE r.account_id = @account
            UNION ALL
            SELECT 'Restriction', 'SuspensionReleased', l.id, l.released_at, l.released_at, NULL, NULL,
                CASE WHEN r.shop_id IS NULL THEN 'Account' ELSE 'Shop' END,
                CASE WHEN r.shop_id IS NULL THEN ARRAY[]::uuid[] ELSE ARRAY[r.shop_id] END,
                'restriction-scope', l.version, NULL, r.mode, r.id, NULL, NULL, NULL, NULL
            FROM public.operational_restriction_releases l
            JOIN public.operational_restrictions r ON r.id = l.restriction_id AND r.account_id = l.account_id
            WHERE l.account_id = @account
            UNION ALL
            SELECT 'Closure', CASE WHEN c.shop_id IS NULL THEN 'AccountClosed' ELSE 'ShopClosed' END, c.id, c.recorded_at,
                c.recorded_at, NULL, NULL, CASE WHEN c.shop_id IS NULL THEN 'Account' ELSE 'Shop' END,
                ARRAY(SELECT t.shop_id FROM public.operational_closure_targets t WHERE t.closure_id = c.id
                    AND t.account_id = c.account_id ORDER BY 1),
                'closure', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL
            FROM public.operational_closures c WHERE c.account_id = @account
            UNION ALL
            SELECT 'Closure', 'ShopReopened', o.id, o.reopened_at, o.reopened_at, o.access_ends_at, NULL, 'Shop',
                ARRAY[o.shop_id], 'reopening', o.version, o.term_id, NULL, o.closure_id, NULL, NULL, NULL, NULL
            FROM public.operational_closure_reopenings o WHERE o.account_id = @account
        ), visible AS (
            SELECT {Columns}, (kind || ':' || source_id::text) COLLATE "C" AS sort_key FROM events
            WHERE family = ANY(@families) AND (@shop::uuid IS NULL OR scope = 'Account' OR @shop::uuid = ANY(shop_ids))
        )
        """;

    internal static readonly string Page = Events + """
        SELECT * FROM visible
        WHERE (@fence_at::timestamptz IS NULL OR (recorded_at, sort_key) <= (@fence_at::timestamptz, @fence_key::text COLLATE "C"))
            AND (@after_at::timestamptz IS NULL OR (recorded_at, sort_key) < (@after_at::timestamptz, @after_key::text COLLATE "C"))
        ORDER BY recorded_at DESC, sort_key DESC
        LIMIT @take
        """;

    internal static readonly string FenceCount = Events + """
        SELECT count(*) AS "Value" FROM visible
        WHERE @fence_at::timestamptz IS NULL OR (recorded_at, sort_key) <= (@fence_at::timestamptz, @fence_key::text COLLATE "C")
        """;
}
