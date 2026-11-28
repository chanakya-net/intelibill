using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// P07-05 provider money report. Payment, refund and order facts stay under their account-scoped row security; a
/// Billing report reads them only through one <c>SECURITY DEFINER</c> entry point that re-checks the live provider
/// identity and the whole session lifetime on trusted credential time, refuses any other request, worker or account
/// context, and switches owner-only read policies on for the length of the call only. No settlement fact is stored:
/// none exists yet.
/// </summary>
public partial class BillingMoneyReporting : Migration
{
    private static readonly string[] SourceTables =
    [
        "verified_payments", "manual_payment_receipts", "refund_requests", "checkout_orders",
        "checkout_order_acceptances", "payment_events",
    ];

    /// <summary>Every transaction-scoped context the licensing service sets; none may be active during a report read.</summary>
    private static readonly string[] ForeignContexts =
    [
        "app.active_shop_id", "app.affiliation_request_id", "app.affiliation_shop_id", "app.billing_account_id",
        "app.billing_actor_id", "app.billing_money_report", "app.catalogue_admin_id", "app.catalogue_public_read",
        "app.coverage_exception_applying_id", "app.coverage_exception_id", "app.coverage_transfer_id",
        "app.current_user_id", "app.development_gateway", "app.entitlement_account_id", "app.entitlement_replay_id",
        "app.exception_admin_id", "app.exception_evaluated_at", "app.exception_session_id", "app.gateway_account",
        "app.gateway_configuration", "app.gateway_environment", "app.grant_admin_id", "app.manual_admin_id",
        "app.manual_order_id", "app.manual_receipt_id", "app.manual_session_id", "app.notice_email_clock",
        "app.notice_email_reason", "app.notice_email_worker", "app.notification_planner", "app.payment_attempt_id",
        "app.provider_admin_id", "app.provider_session_id", "app.reduction_due_scan", "app.replacement_evaluated_at",
        "app.replacement_id", "app.restriction_account_id", "app.slot_assignment_id", "app.status_shop_id",
        "app.trial_delivery_id", "app.trial_extension_admin_id", "app.trial_preview_replay",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        AddHistoryIndexes(migrationBuilder);
        AddReportPolicies(migrationBuilder);
        AddReaderCheck(migrationBuilder);
        AddFactRows(migrationBuilder);
        AddEntryPoint(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION public.billing_money_facts(uuid, uuid, uuid, text, timestamp with time zone,
                timestamp with time zone, timestamp with time zone);
            DROP FUNCTION public.billing_money_fact_rows(uuid, text, timestamp with time zone, timestamp with time zone,
                timestamp with time zone);
            DROP FUNCTION public.require_billing_money_reader(uuid, uuid);
            DROP INDEX public.refund_observations_reservation_sequence;
            DROP INDEX public.payment_events_order_sequence;
            """);
        foreach (var table in SourceTables)
            migrationBuilder.Sql($"DROP POLICY billing_money_report ON public.{table};");
    }

    /// <summary>The as-of folds read each refund's and order's history in append order, not by a scan per row.</summary>
    private static void AddHistoryIndexes(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE INDEX refund_observations_reservation_sequence ON public.refund_observations (reservation_id, observation_id);
            CREATE INDEX payment_events_order_sequence ON public.payment_events (account_id, order_id, sequence);
            """);

    /// <summary>Owner-only and only while the report entry point has switched the read on for its own call.</summary>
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

    /// <summary>
    /// The live Billing identity and a session inside its MFA start, 30-minute idle and 12-hour absolute windows on
    /// trusted credential time (never the requested report cutoff), with no other context in the transaction.
    /// </summary>
    private static void AddReaderCheck(MigrationBuilder migrationBuilder)
    {
        var contexts = string.Join(", ", ForeignContexts.Select(name => $"'{name}'"));
        migrationBuilder.Sql($$"""
            CREATE FUNCTION public.require_billing_money_reader(p_admin uuid, p_session uuid) RETURNS void
                LANGUAGE plpgsql VOLATILE SET search_path TO pg_catalog AS $$
            DECLARE credential timestamp with time zone := public.refund_credential_now();
            BEGIN
                IF EXISTS (SELECT FROM unnest(ARRAY[{{contexts}}]) AS scope(name)
                        WHERE nullif(current_setting(scope.name, true), '') IS NOT NULL)
                    OR NOT EXISTS (
                        SELECT FROM public.admin_identities i
                        JOIN public.admin_sessions s ON s.admin_id = i.id
                        WHERE i.id = p_admin AND s.id = p_session AND s.revoked_at IS NULL
                          AND s.mfa_verified_at <= credential AND credential < s.created_at + interval '12 hours'
                          AND credential < s.last_seen_at + interval '30 minutes'
                          AND i.deactivated_at IS NULL AND i.mfa_enrolled_at IS NOT NULL AND (i.capabilities & 2) <> 0) THEN
                    RAISE EXCEPTION 'Money reporting requires a live Billing session' USING ERRCODE = '42501';
                END IF;
            END $$;
            REVOKE ALL ON FUNCTION public.require_billing_money_reader(uuid, uuid) FROM PUBLIC;
            """);
    }

    private static void AddEntryPoint(MigrationBuilder migrationBuilder) =>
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
            """);
}
