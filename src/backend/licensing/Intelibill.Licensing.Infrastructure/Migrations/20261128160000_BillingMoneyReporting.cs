using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// P07-05 provider money report. Payment, refund and order facts stay under their account-scoped row security; a
/// Billing report reads them only through two <c>SECURITY DEFINER</c> entry points that re-check the live provider
/// identity and session, refuse merchant or account context, and switch owner-only read policies on for the length of the call only.
/// No settlement fact is stored: none exists yet.
/// </summary>
public partial class BillingMoneyReporting : Migration
{
    private static readonly string[] SourceTables =
    [
        "verified_payments", "manual_payment_receipts", "refund_requests", "checkout_orders",
        "checkout_order_acceptances", "payment_events",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        AddReportPolicies(migrationBuilder);
        AddReaderCheck(migrationBuilder);
        AddFactRows(migrationBuilder);
        AddEntryPoints(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION public.billing_money_fence(uuid, uuid, uuid, text, timestamp with time zone);
            DROP FUNCTION public.billing_money_facts(uuid, uuid, uuid, text, timestamp with time zone,
                timestamp with time zone, timestamp with time zone);
            DROP FUNCTION public.billing_money_fact_rows(uuid, text, timestamp with time zone, timestamp with time zone,
                timestamp with time zone);
            DROP FUNCTION public.require_billing_money_reader(uuid, uuid);
            """);
        foreach (var table in SourceTables)
            migrationBuilder.Sql($"DROP POLICY billing_money_report ON public.{table};");
    }

    /// <summary>Owner-only and only while a report entry point has switched the read on for its own call.</summary>
    private static void AddReportPolicies(MigrationBuilder migrationBuilder)
    {
        var tables = string.Join(", ", SourceTables.Select(table => $"'{table}'"));
        migrationBuilder.Sql($$"""
            DO $$
            DECLARE source_table text;
            BEGIN
                FOREACH source_table IN ARRAY ARRAY[{{tables}}] LOOP
                    EXECUTE format('CREATE POLICY billing_money_report ON public.%I FOR SELECT TO %I USING ('
                        || 'pg_catalog.current_setting(''app.billing_money_report'', true) = ''on'')',
                        source_table, current_user);
                END LOOP;
            END $$;
            """);
    }

    /// <summary>The live Billing identity and session, with no merchant, account or payment context in the transaction.</summary>
    private static void AddReaderCheck(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.require_billing_money_reader(p_admin uuid, p_session uuid) RETURNS void
                LANGUAGE plpgsql STABLE SET search_path TO pg_catalog AS $$
            BEGIN
                IF EXISTS (SELECT FROM unnest(ARRAY[
                        'app.active_shop_id', 'app.current_user_id', 'app.billing_account_id', 'app.billing_actor_id',
                        'app.entitlement_account_id', 'app.status_shop_id', 'app.payment_attempt_id',
                        'app.manual_admin_id', 'app.manual_order_id', 'app.restriction_account_id'
                    ]) AS scope(name) WHERE nullif(current_setting(scope.name, true), '') IS NOT NULL)
                    OR NOT EXISTS (
                        SELECT FROM public.admin_identities i
                        JOIN public.admin_sessions s ON s.admin_id = i.id
                        WHERE i.id = p_admin AND s.id = p_session AND s.revoked_at IS NULL
                          AND i.deactivated_at IS NULL AND i.mfa_enrolled_at IS NOT NULL AND (i.capabilities & 2) <> 0) THEN
                    RAISE EXCEPTION 'Money reporting requires a live Billing session' USING ERRCODE = '42501';
                END IF;
            END $$;
            REVOKE ALL ON FUNCTION public.require_billing_money_reader(uuid, uuid) FROM PUBLIC;
            """);

    private static void AddEntryPoints(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.billing_money_facts(p_admin uuid, p_session uuid, p_account uuid, p_currency text,
                p_from timestamp with time zone, p_to timestamp with time zone, p_cutoff timestamp with time zone)
                RETURNS TABLE(fact_kind text, fact_id uuid, account_id uuid, order_id uuid, event_at timestamp with time zone,
                    status text, amount_paise bigint, currency text, source text, provenance_at timestamp with time zone,
                    provenance_basis text, order_kind text, expires_at timestamp with time zone, shop_count integer)
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path TO pg_catalog
            AS $$
            BEGIN
                PERFORM public.require_billing_money_reader(p_admin, p_session);
                PERFORM set_config('app.billing_money_report', 'on', true);
                RETURN QUERY SELECT * FROM public.billing_money_fact_rows(p_account, p_currency, p_from, p_to, p_cutoff);
                PERFORM set_config('app.billing_money_report', '', true);
            END $$;
            REVOKE ALL ON FUNCTION public.billing_money_facts(uuid, uuid, uuid, text, timestamp with time zone,
                timestamp with time zone, timestamp with time zone) FROM PUBLIC;

            -- Append-only inputs counted per source through the frozen cutoff; any insert at or before it changes the fence.
            CREATE FUNCTION public.billing_money_fence(p_admin uuid, p_session uuid, p_account uuid, p_currency text,
                p_cutoff timestamp with time zone) RETURNS text
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path TO pg_catalog
            AS $$
            DECLARE fence text;
            BEGIN
                PERFORM public.require_billing_money_reader(p_admin, p_session);
                PERFORM set_config('app.billing_money_report', 'on', true);
                fence := concat_ws(':', p_currency,
                    (SELECT count(*) FROM public.verified_payments v
                        WHERE (p_account IS NULL OR v.account_id = p_account) AND v.verified_at <= p_cutoff),
                    (SELECT count(*) FROM public.manual_payment_receipts m
                        WHERE (p_account IS NULL OR m.account_id = p_account) AND m.verified_at <= p_cutoff),
                    (SELECT count(*) FROM public.refund_requests r
                        WHERE (p_account IS NULL OR r.account_id = p_account) AND r.requested_at <= p_cutoff),
                    (SELECT count(*) FROM public.refund_approvals a
                        WHERE (p_account IS NULL OR a.account_id = p_account) AND a.decided_at <= p_cutoff),
                    (SELECT count(*) FROM public.refund_observations o
                        JOIN public.refund_attempts t ON t.reservation_id = o.reservation_id
                        WHERE (p_account IS NULL OR t.account_id = p_account) AND o.observed_at <= p_cutoff),
                    (SELECT count(*) FROM public.checkout_order_acceptances c
                        WHERE (p_account IS NULL OR c.account_id = p_account) AND c.accepted_at <= p_cutoff),
                    (SELECT count(*) FROM public.payment_events e
                        WHERE (p_account IS NULL OR e.account_id = p_account) AND e.recorded_at <= p_cutoff));
                PERFORM set_config('app.billing_money_report', '', true);
                RETURN fence;
            END $$;
            REVOKE ALL ON FUNCTION public.billing_money_fence(uuid, uuid, uuid, text, timestamp with time zone) FROM PUBLIC;
            """);
}
