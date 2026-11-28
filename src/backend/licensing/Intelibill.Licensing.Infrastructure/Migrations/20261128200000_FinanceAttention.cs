using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// P07-06 provider finance attention queue. Underlying P03/P06 payment, case, refund and billing-document tables keep
/// their account-scoped forced row security; Billing reads unresolved items only through one <c>SECURITY DEFINER</c>
/// entry point reusing <c>require_billing_money_reader</c> and the owner-only <c>app.billing_money_report</c> switch
/// for the length of the call only.
/// </summary>
public partial class FinanceAttention : Migration
{
    private static readonly string[] AdditionalSourceTables =
    [
        "payment_attempts",
        "payment_attempt_sessions",
        "payment_routing_events",
        "payment_fulfilments",
        "payment_confirmations",
        "billing_document_versions",
        "capacity_increases",
        "scheduled_capacity_reductions",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        AddLookupIndexes(migrationBuilder);
        AddAttentionPolicies(migrationBuilder);
        AddFactRows(migrationBuilder);
        AddEntryPoint(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION public.finance_attention_facts(
                uuid,
                uuid,
                uuid,
                text,
                timestamp with time zone,
                text,
                interval);
            DROP FUNCTION public.finance_attention_fact_rows(
                uuid,
                text,
                timestamp with time zone,
                text,
                interval);
            DROP INDEX public.payment_attempts_account_created;
            DROP INDEX public.unmatched_payments_observed_case;
            DROP INDEX public.payment_routing_events_unavailable;
            DROP INDEX public.payment_confirmations_issued_account_order;
            DROP INDEX public.refund_work_finance_attention;
            """);
        foreach (var table in AdditionalSourceTables)
        {
            migrationBuilder.Sql($"DROP POLICY finance_attention_report ON public.{table};");
        }
    }

    /// <summary>Narrow provider-wide status, routing, case and confirmation issuance-time indexes.</summary>
    private static void AddLookupIndexes(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE INDEX refund_work_finance_attention
                ON public.refund_work (state, reservation_id)
                WHERE state IN ('Unknown', 'Failed');
            CREATE INDEX payment_confirmations_issued_account_order
                ON public.payment_confirmations (issued_at, account_id, order_id);
            CREATE INDEX payment_routing_events_unavailable
                ON public.payment_routing_events (attempt_id, sequence DESC)
                WHERE kind = 'Unavailable';
            CREATE INDEX unmatched_payments_observed_case
                ON public.unmatched_payments (observed_at, case_id);
            CREATE INDEX payment_attempts_account_created
                ON public.payment_attempts (account_id, created_at, attempt_id);
            """);

    /// <summary>Owner-only and active only while the finance attention entry point enables the report switch.</summary>
    private static void AddAttentionPolicies(MigrationBuilder migrationBuilder)
    {
        var tables = string.Join(", ", AdditionalSourceTables.Select(table => $"'{table}'"));
        migrationBuilder.Sql($$"""
            DO $$
            DECLARE source_table text;
            BEGIN
                FOREACH source_table IN ARRAY ARRAY[{{tables}}] LOOP
                    EXECUTE format('CREATE POLICY finance_attention_report ON public.%I FOR SELECT TO %I USING ('
                        || 'pg_catalog.current_setting(''app.billing_money_report'', true) = ''on'')',
                        source_table, current_user);
                END LOOP;
            END $$;
            """);
    }

    private static void AddEntryPoint(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.finance_attention_facts(
                p_admin uuid,
                p_session uuid,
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
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path TO pg_catalog
            AS $$
            BEGIN
                PERFORM public.require_billing_money_reader(p_admin, p_session);
                PERFORM set_config('app.billing_money_report', 'on', true);
                BEGIN
                    RETURN QUERY SELECT * FROM public.finance_attention_fact_rows(
                        p_account,
                        p_kind,
                        p_evaluated_at,
                        p_policy_status,
                        p_invoice_target);
                EXCEPTION WHEN OTHERS THEN
                    PERFORM set_config('app.billing_money_report', '', true);
                    RAISE;
                END;
                PERFORM set_config('app.billing_money_report', '', true);
            END $$;
            REVOKE ALL ON FUNCTION public.finance_attention_facts(
                uuid,
                uuid,
                uuid,
                text,
                timestamp with time zone,
                text,
                interval) FROM PUBLIC;
            """);
}
