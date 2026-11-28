using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// P07-07 provider access and delivery attention queue. Underlying licensing tables keep their account-scoped forced
/// row security; operators read role-filtered attention items only through one <c>SECURITY DEFINER</c> entry point
/// that validates live persisted authority and credential time, refuses foreign contexts, and toggles owner-only
/// <c>app.access_attention_report</c> read policies strictly for that call.
/// </summary>
public partial class AccessAttention : Migration
{
    private static readonly string[] SourceTables =
    [
        "billing_accounts",
        "shop_affiliations",
        "coverage_transfer_bindings",
        "operational_closures",
        "operational_closure_targets",
        "operational_closure_reopenings",
        "operational_restrictions",
        "operational_restriction_releases",
        "operational_restriction_deliveries",
        "operational_restriction_release_deliveries",
        "entitlement_snapshots",
        "entitlement_messages",
        "entitlement_outbox",
        "entitlement_merchant_inbox",
        "offline_device_observations",
        "trial_history",
        "trial_extensions",
        "payment_trial_conversions",
        "complimentary_grants",
        "complimentary_grant_shops",
        "paid_slot_handoffs",
        "coverage_replacement_exceptions",
        "coverage_replacement_exception_approvals",
        "coverage_transfer_proposals",
        "coverage_transfer_progress",
        "capacity_increases",
        "scheduled_capacity_reductions",
        "checkout_orders",
        "verified_payments",
        "manual_payment_receipts",
        "payment_fulfilments",
        "unmatched_payments",
        "payment_review_decisions",
        "refund_approvals",
        "refund_work",
    ];

    private static readonly string[] ForeignContexts =
    [
        "app.access_attention_report",
        "app.active_shop_id",
        "app.affiliation_request_id",
        "app.affiliation_shop_id",
        "app.billing_account_id",
        "app.billing_actor_id",
        "app.billing_money_report",
        "app.catalogue_admin_id",
        "app.catalogue_public_read",
        "app.coverage_exception_applying_id",
        "app.coverage_exception_id",
        "app.coverage_transfer_id",
        "app.current_user_id",
        "app.development_gateway",
        "app.entitlement_account_id",
        "app.entitlement_replay_id",
        "app.exception_admin_id",
        "app.exception_evaluated_at",
        "app.exception_session_id",
        "app.gateway_account",
        "app.gateway_configuration",
        "app.gateway_environment",
        "app.grant_admin_id",
        "app.manual_admin_id",
        "app.manual_order_id",
        "app.manual_receipt_id",
        "app.manual_session_id",
        "app.notice_email_clock",
        "app.notice_email_reason",
        "app.notice_email_worker",
        "app.notification_planner",
        "app.payment_attempt_id",
        "app.provider_admin_id",
        "app.provider_session_id",
        "app.reduction_due_scan",
        "app.replacement_evaluated_at",
        "app.replacement_id",
        "app.restriction_account_id",
        "app.slot_assignment_id",
        "app.status_shop_id",
        "app.trial_delivery_id",
        "app.trial_extension_admin_id",
        "app.trial_preview_replay",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        AddLookupIndexes(migrationBuilder);
        AddAttentionPolicies(migrationBuilder);
        AddReaderCheck(migrationBuilder);
        AddFactRows(migrationBuilder);
        AddEntryPoint(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION public.access_attention_facts(
                uuid,
                uuid,
                uuid,
                text,
                uuid,
                timestamp with time zone,
                integer,
                integer);
            DROP FUNCTION public.access_attention_fact_rows(
                integer,
                uuid,
                text,
                uuid,
                timestamp with time zone,
                timestamp with time zone,
                integer,
                integer);
            DROP FUNCTION public.require_access_attention_reader(uuid, uuid);
            DROP INDEX public.entitlement_outbox_attention_unresolved;
            DROP INDEX public.capacity_increases_attention_open;
            DROP INDEX public.scheduled_capacity_reductions_attention_open;
            DROP INDEX public.admin_recoveries_open_reviewed;
            """);
        foreach (var table in SourceTables)
        {
            migrationBuilder.Sql($"DROP POLICY access_attention_report ON public.{table};");
        }
    }

    private static void AddLookupIndexes(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE INDEX entitlement_outbox_attention_unresolved
                ON public.entitlement_outbox (status, account_id, event_id)
                WHERE status IN ('DeadLetter', 'NeedsReview');
            CREATE INDEX capacity_increases_attention_open
                ON public.capacity_increases (account_id, order_id)
                WHERE state IN ('Pending', 'NeedsReview');
            CREATE INDEX scheduled_capacity_reductions_attention_open
                ON public.scheduled_capacity_reductions (account_id, schedule_id)
                WHERE state IN ('Scheduled', 'Funded', 'Applying', 'NeedsResolution', 'NeedsReview');
            CREATE INDEX admin_recoveries_open_reviewed
                ON public.admin_recoveries (grant_expires_at, id)
                WHERE kind = 2 AND redeemed_at IS NULL AND retired_at IS NULL;
            """);

    private static void AddAttentionPolicies(MigrationBuilder migrationBuilder)
    {
        var tables = string.Join(", ", SourceTables.Select(table => $"'{table}'"));
        migrationBuilder.Sql($$"""
            DO $$
            DECLARE source_table text;
            BEGIN
                FOREACH source_table IN ARRAY ARRAY[{{tables}}] LOOP
                    EXECUTE format('CREATE POLICY access_attention_report ON public.%I FOR SELECT TO %I USING ('
                        || 'pg_catalog.current_setting(''app.access_attention_report'', true) = ''on'')',
                        source_table, current_user);
                END LOOP;
            END $$;
            """);
    }

    private static void AddReaderCheck(MigrationBuilder migrationBuilder)
    {
        var contexts = string.Join(", ", ForeignContexts.Select(name => $"'{name}'"));
        migrationBuilder.Sql($$"""
            CREATE FUNCTION public.require_access_attention_reader(p_admin uuid, p_session uuid) RETURNS integer
                LANGUAGE plpgsql VOLATILE SET search_path TO pg_catalog AS $$
            DECLARE
                credential timestamp with time zone := public.refund_credential_now();
                caps integer;
            BEGIN
                IF EXISTS (SELECT FROM unnest(ARRAY[{{contexts}}]) AS scope(name)
                        WHERE nullif(current_setting(scope.name, true), '') IS NOT NULL) THEN
                    RAISE EXCEPTION 'Access attention refuses active foreign or report context' USING ERRCODE = '42501';
                END IF;
                SELECT i.capabilities INTO caps
                FROM public.admin_identities i
                JOIN public.admin_sessions s ON s.admin_id = i.id
                WHERE i.id = p_admin
                  AND s.id = p_session
                  AND s.revoked_at IS NULL
                  AND s.mfa_verified_at <= credential
                  AND credential < s.created_at + interval '12 hours'
                  AND credential < s.last_seen_at + interval '30 minutes'
                  AND i.deactivated_at IS NULL
                  AND i.mfa_enrolled_at IS NOT NULL
                  AND (i.capabilities & 31) <> 0;
                IF caps IS NULL THEN
                    RAISE EXCEPTION 'Access attention requires a live authorized provider session' USING ERRCODE = '42501';
                END IF;
                RETURN caps;
            END $$;
            REVOKE ALL ON FUNCTION public.require_access_attention_reader(uuid, uuid) FROM PUBLIC;
            """);
    }

    private static void AddEntryPoint(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.access_attention_facts(
                p_admin uuid,
                p_session uuid,
                p_account uuid,
                p_kind text,
                p_item_id uuid,
                p_evaluated_at timestamp with time zone,
                p_ending_within_minutes integer,
                p_ack_age_minutes integer)
                RETURNS TABLE(
                    item_kind text,
                    sub_kind text,
                    item_id uuid,
                    account_id uuid,
                    shop_id uuid,
                    affiliation_id uuid,
                    term_id uuid,
                    exception_id uuid,
                    transfer_id uuid,
                    case_id uuid,
                    recovery_id uuid,
                    affected_shop_count integer,
                    source_at timestamp with time zone,
                    expires_at timestamp with time zone,
                    status text,
                    detail text,
                    actor_guidance text,
                    saved_state text,
                    saved_account_revision bigint,
                    saved_shop_revision bigint,
                    saved_at timestamp with time zone,
                    applied_account_revision bigint,
                    applied_shop_revision bigint,
                    merchant_applied_at timestamp with time zone,
                    event_id uuid,
                    message_kind text,
                    outbox_status text,
                    failure_code text,
                    attempts integer,
                    generation bigint,
                    device_observation_state text,
                    observed_devices integer,
                    outstanding_permits integer,
                    known_permit_end timestamp with time zone,
                    last_contact_at timestamp with time zone,
                    last_synchronized_at timestamp with time zone,
                    last_permit_issued_at timestamp with time zone,
                    authority_verified_at timestamp with time zone,
                    permit_account_revision bigint,
                    permit_shop_revision bigint,
                    disconnected_queues text,
                    recovery_reason text,
                    recovery_verification text,
                    action_kind text,
                    action_shop_id uuid,
                    action_focus text)
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path TO pg_catalog
            AS $$
            DECLARE
                v_caps integer;
                v_credential timestamp with time zone;
            BEGIN
                v_caps := public.require_access_attention_reader(p_admin, p_session);
                v_credential := public.refund_credential_now();
                PERFORM set_config('app.access_attention_report', 'on', true);
                BEGIN
                    RETURN QUERY SELECT * FROM public.access_attention_fact_rows(
                        v_caps,
                        p_account,
                        p_kind,
                        p_item_id,
                        p_evaluated_at,
                        v_credential,
                        p_ending_within_minutes,
                        p_ack_age_minutes);
                EXCEPTION WHEN OTHERS THEN
                    PERFORM set_config('app.access_attention_report', '', true);
                    RAISE;
                END;
                PERFORM set_config('app.access_attention_report', '', true);
            END $$;
            REVOKE ALL ON FUNCTION public.access_attention_facts(
                uuid,
                uuid,
                uuid,
                text,
                uuid,
                timestamp with time zone,
                integer,
                integer) FROM PUBLIC;
            """);
}
