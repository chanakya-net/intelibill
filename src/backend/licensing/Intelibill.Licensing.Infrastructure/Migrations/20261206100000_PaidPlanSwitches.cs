using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261206100000_PaidPlanSwitches")]
public sealed class PaidPlanSwitches : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.payment_fulfilments ADD COLUMN plan_switch_at timestamptz,
                ADD CONSTRAINT payment_fulfilments_plan_switch_check CHECK (plan_switch_at IS NULL OR
                    (isfinite(plan_switch_at) AND predecessor_term_id IS NOT NULL AND grace_days_included = 0
                        AND plan_switch_at >= fulfilled_at AND plan_switch_at < fulfilled_at + interval '1 second'));
            ALTER TABLE public.paid_fresh_starts DROP CONSTRAINT paid_fresh_starts_kind_check,
                ADD CONSTRAINT paid_fresh_starts_kind_check
                    CHECK (kind IN ('FirstPurchase','TrialConversion','RestoredAccess','PlanSwitch'));
            """);
        migrationBuilder.Sql("""
            ALTER TABLE public.payment_confirmations ADD CONSTRAINT payment_confirmations_account_confirmation_key
                UNIQUE (account_id, confirmation_id);
            CREATE TABLE public.plan_switch_credit_allocations (
                account_id uuid NOT NULL, order_id uuid NOT NULL, confirmation_id uuid NOT NULL,
                amount_paise bigint NOT NULL CHECK (amount_paise > 0),
                PRIMARY KEY (account_id, confirmation_id),
                FOREIGN KEY (account_id, order_id) REFERENCES public.payment_fulfilments (account_id, order_id),
                FOREIGN KEY (account_id, confirmation_id) REFERENCES public.payment_confirmations (account_id, confirmation_id));
            ALTER TABLE public.plan_switch_credit_allocations ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.plan_switch_credit_allocations FORCE ROW LEVEL SECURITY;
            CREATE POLICY account_read ON public.plan_switch_credit_allocations FOR SELECT USING (
                account_id=nullif(current_setting('app.billing_account_id', true),'')::uuid);
            CREATE POLICY billing_lookup_owner_read ON public.plan_switch_credit_allocations FOR SELECT TO CURRENT_USER
                USING (current_setting('app.billing_lookup', true)='on');
            CREATE POLICY fulfilment_insert ON public.plan_switch_credit_allocations FOR INSERT WITH CHECK (
                account_id=nullif(current_setting('app.billing_account_id', true),'')::uuid AND EXISTS (
                    SELECT FROM public.payment_fulfilments f WHERE f.account_id=plan_switch_credit_allocations.account_id
                        AND f.order_id=plan_switch_credit_allocations.order_id AND f.plan_switch_at IS NOT NULL
                        AND (f.attempt_id=nullif(current_setting('app.payment_attempt_id', true),'')::uuid
                            OR f.manual_receipt_id=nullif(current_setting('app.manual_receipt_id', true),'')::uuid)));
            CREATE TRIGGER retain_rows BEFORE UPDATE OR DELETE ON public.plan_switch_credit_allocations
                FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
            CREATE TRIGGER retain_table BEFORE TRUNCATE ON public.plan_switch_credit_allocations
                FOR EACH STATEMENT EXECUTE FUNCTION public.retain_entitlement_evidence();
            """);
        migrationBuilder.Sql(MoneyOrderProjection(LegacyOrderProjection, SwitchOrderProjection));
        migrationBuilder.Sql(SlotAssignmentTail("t.ends_at", "public.term_effective_paid_through(ps.account_id, ps.term_id)"));
        migrationBuilder.Sql(RefundBalance("coalesce((SELECT amount_paise FROM public.plan_switch_credit_allocations " +
            "WHERE account_id=scope_account AND confirmation_id=scope_confirmation), 0)"));
        migrationBuilder.Sql(CoverageReads(
            "(SELECT s.plan_switch_at FROM public.payment_fulfilments s " +
            "WHERE s.account_id=t.account_id AND s.predecessor_term_id=t.term_id)",
            "coalesce(pf.plan_switch_at, pf.fulfilled_at, t.starts_at)",
            """
            AND NOT EXISTS (SELECT FROM public.payment_fulfilments sw WHERE sw.account_id=ac AND sw.predecessor_term_id=ct.term_id
                AND sw.plan_switch_at IS NOT NULL AND (at_time IS NULL OR sw.plan_switch_at <= at_time))
            """));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(MoneyOrderProjection(SwitchOrderProjection, LegacyOrderProjection));
        migrationBuilder.Sql(SlotAssignmentTail("public.term_effective_paid_through(ps.account_id, ps.term_id)", "t.ends_at"));
        migrationBuilder.Sql(RefundBalance("0"));
        migrationBuilder.Sql(CoverageReads("null::timestamptz", "coalesce(pf.fulfilled_at, t.starts_at)", string.Empty));
        migrationBuilder.Sql("""
            ALTER TABLE public.paid_fresh_starts DROP CONSTRAINT paid_fresh_starts_kind_check,
                ADD CONSTRAINT paid_fresh_starts_kind_check CHECK (kind IN ('FirstPurchase','TrialConversion','RestoredAccess'));
            DROP TABLE public.plan_switch_credit_allocations;
            ALTER TABLE public.payment_confirmations DROP CONSTRAINT payment_confirmations_account_confirmation_key;
            ALTER TABLE public.payment_fulfilments DROP COLUMN plan_switch_at;
            """);
    }
#pragma warning restore CA1062

    private const string LegacyOrderProjection = """
        WHEN o.snapshot->>'startRule' = 'CapacityIncrease' THEN 'CapacityIncrease' ELSE 'Renewal' END AS kind,
                least(o.expires_at, CASE
        """;

    private const string SwitchOrderProjection = """
        WHEN o.snapshot->>'startRule' IN ('CapacityIncrease','PlanSwitch') THEN o.snapshot->>'startRule' ELSE 'Renewal' END AS kind,
                least(o.expires_at, CASE
                    WHEN o.snapshot->>'startRule' = 'PlanSwitch' THEN (o.snapshot->'planSwitch'->>'priorEndsAt')::timestamptz
        """;

    private static string MoneyOrderProjection(string previous, string next) => $$"""
        DO $migration$
        DECLARE original text := pg_get_functiondef(
            'public.billing_money_fact_rows(uuid,text,timestamptz,timestamptz,timestamptz)'::regprocedure);
        BEGIN
            IF position($before${{previous}}$before$ IN original) = 0 THEN
                RAISE EXCEPTION 'Expected money report order projection is missing';
            END IF;
            EXECUTE replace(original, $before${{previous}}$before$, $after${{next}}$after$);
        END
        $migration$;
        """;

    // Preserve the slot reader's existing authorization and scoped reads. A monthly successor can end before
    // its replaced annual term's original boundary, so order its slot lineage by the effective boundary.
    private static string SlotAssignmentTail(string previous, string next) => $$"""
        DO $migration$
        DECLARE original text := pg_get_functiondef('public.slot_assignment_status(uuid,uuid,timestamptz)'::regprocedure);
        BEGIN
            IF position('ORDER BY {{previous}} DESC LIMIT 1;' IN original) = 0 THEN
                RAISE EXCEPTION 'Expected slot assignment lineage ordering is missing';
            END IF;
            EXECUTE replace(original, 'ORDER BY {{previous}} DESC LIMIT 1;', 'ORDER BY {{next}} DESC LIMIT 1;');
        END
        $migration$;
        """;

    private static string RefundBalance(string credited) => $$"""
        CREATE OR REPLACE FUNCTION public.refund_receipt_occupied_paise(scope_account uuid, scope_confirmation uuid) RETURNS bigint
        LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
            SELECT coalesce(sum(held.amount_paise), 0)::bigint + {{credited}} FROM (
                SELECT DISTINCT ON (a.reservation_id) a.amount_paise FROM public.refund_approvals a
                WHERE a.account_id=scope_account AND a.confirmation_id=scope_confirmation ORDER BY a.reservation_id) held
        $$;
        """;

#pragma warning disable IB1003 // Preserve the SQL literal in this published migration.
    private static string CoverageReads(string cutoff, string linkReadyAt, string supersededFilter) => $$"""
        CREATE OR REPLACE FUNCTION public.term_effective_paid_through(scope_account uuid, scope_term uuid) RETURNS timestamp with time zone
            LANGUAGE sql STABLE
            SET search_path TO 'pg_catalog'
            AS $$
            SELECT least({{cutoff}}, coalesce(
                (SELECT new_paid_through FROM public.refund_boundary(scope_account, scope_term)),
                t.ends_at))
            FROM public.subscription_coverage_terms t
            WHERE t.account_id = scope_account AND t.term_id = scope_term
        $$;

        CREATE OR REPLACE FUNCTION public.term_effective_access_end(scope_account uuid, scope_term uuid) RETURNS timestamp with time zone
            LANGUAGE sql STABLE
            SET search_path TO 'pg_catalog'
            AS $$
            SELECT least({{cutoff}}, coalesce(
                (SELECT new_access_ends_at FROM public.refund_boundary(scope_account, scope_term)),
                CASE WHEN f.basis = 'Paid'
                     AND NOT EXISTS (SELECT FROM public.payment_fulfilments s
                         WHERE s.account_id = t.account_id AND s.predecessor_term_id = t.term_id
                           AND NOT EXISTS (SELECT FROM public.paid_fresh_starts pf
                               WHERE pf.account_id = s.account_id AND pf.order_id = s.order_id
                                 AND pf.kind = 'RestoredAccess'))
                     AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes c
                         WHERE c.account_id = t.account_id AND c.term_id = t.term_id
                           AND c.kind = 'ScheduleCancellation'
                           AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes w
                               WHERE w.account_id = c.account_id AND w.withdraws_change_id = c.change_id))
                    THEN t.ends_at + interval '168 hours'
                    ELSE t.ends_at END))
            FROM public.subscription_coverage_terms t
            LEFT JOIN public.subscription_term_facts f USING (account_id, term_id)
            WHERE t.account_id = scope_account AND t.term_id = scope_term
        $$;

        CREATE OR REPLACE FUNCTION public.shop_effective_paid_link(ac uuid, shop uuid, request uuid, at_time timestamptz)
        RETURNS TABLE(term_id uuid, coverage_from timestamptz, coverage_ends_at timestamptz, slot_assignment_id uuid,
            handoff_id uuid, handoff_generation bigint, is_released boolean)
            LANGUAGE sql STABLE
            SET search_path TO 'pg_catalog'
            AS $$
            WITH candidate_terms AS (
                SELECT DISTINCT p.term_id FROM public.payment_fulfilment_shops p
                WHERE p.account_id = ac AND p.shop_id = shop
                    AND (request IS NULL OR p.affiliation_request_id = request)
                UNION
                SELECT DISTINCT a.term_id FROM public.shop_affiliations a
                WHERE a.account_id = ac AND a.shop_id = shop AND a.term_id IS NOT NULL
                    AND (request IS NULL OR a.request_id = request)
                UNION
                SELECT DISTINCT h.term_id FROM public.paid_slot_handoffs h
                WHERE h.account_id = ac AND (h.incoming_shop_id = shop OR h.outgoing_shop_id = shop)
                    AND (request IS NULL OR (h.incoming_shop_id = shop AND h.incoming_affiliation_id = request)
                        OR (h.outgoing_shop_id = shop AND h.outgoing_affiliation_id = request))
            ), links AS (
                SELECT ct.term_id,
                    i.interval_starts_at,
                    CASE WHEN i.handoff_id IS NOT NULL AND i.is_final_holder THEN i.interval_starts_at
                        ELSE pfs.coverage_from END AS reported_from,
                    CASE WHEN i.is_final_holder THEN NULL::timestamptz ELSE i.interval_ends_at END AS handoff_ends_at,
                    i.slot_assignment_id,
                    i.handoff_id,
                    i.handoff_generation,
                    NOT i.is_final_holder AS is_released,
                    t.ends_at AS term_ends_at,
                    CASE WHEN i.handoff_id IS NOT NULL AND i.is_final_holder
                        THEN greatest({{linkReadyAt}}, i.interval_starts_at)
                        ELSE greatest({{linkReadyAt}},
                            coalesce(pfs.coverage_from, {{linkReadyAt}})) END AS rank_at
                FROM candidate_terms ct
                JOIN public.subscription_coverage_terms t ON t.account_id = ac AND t.term_id = ct.term_id
                LEFT JOIN public.payment_fulfilments pf ON pf.account_id = ac AND pf.term_id = ct.term_id
                CROSS JOIN LATERAL public.term_paid_slot_intervals(ac, ct.term_id) i
                LEFT JOIN public.payment_fulfilment_shops pfs
                    ON pfs.account_id = ac AND pfs.term_id = ct.term_id
                    AND pfs.shop_id = i.shop_id AND pfs.affiliation_request_id = i.affiliation_request_id
                WHERE i.shop_id = shop
                    {{supersededFilter}}
                    AND (request IS NULL OR i.affiliation_request_id = request)
                    AND (at_time IS NULL
                        OR ({{linkReadyAt}} <= at_time
                            AND (pfs.coverage_from IS NULL OR pfs.coverage_from <= at_time)))
            )
            SELECT l.term_id, l.reported_from AS coverage_from, l.handoff_ends_at AS coverage_ends_at,
                l.slot_assignment_id, l.handoff_id, l.handoff_generation, l.is_released
            FROM links l
            ORDER BY l.rank_at DESC, l.term_ends_at DESC
            LIMIT 1
        $$;
        """;
#pragma warning restore IB1003
}
