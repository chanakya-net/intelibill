using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// <c>NotificationEmailDeliveryPolicy</c> now decides every notice email claim and transition, and the delivery store
/// writes the change and its history event in one transaction, so the claim and advance functions and the
/// <c>SECURITY DEFINER</c> history trigger are dropped. Discovery across accounts goes through the read-only
/// <c>due_notice_email_candidates</c>, which returns only the keys of a small batch of due deliveries and only to the
/// email worker with the planner context and no other scope. The runtime role, only while that worker scope is on and
/// names the delivery's billing account, may lock and change a delivery that has no outcome yet, never back to
/// <c>Pending</c>, and record a history event only for a delivery of that account that its own transaction changed,
/// with the delivery's new state and attempt. The <c>refuse_notification_evidence_mutation</c> triggers stay.
/// </summary>
public partial class MoveNoticeEmailDeliveryToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE FUNCTION public.due_notice_email_candidates(p_due timestamptz, p_clock timestamptz, p_limit integer)
                RETURNS TABLE(id uuid, account_id uuid)
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO pg_catalog AS $$
                SELECT c.id, c.account_id
                FROM (
                    (SELECT d.id, d.account_id, d.lease_expires_at AS ready_at FROM public.notification_email_deliveries d
                     WHERE d.state IN ('Sending','Leased') AND d.lease_expires_at <= p_clock
                     ORDER BY d.lease_expires_at, d.id LIMIT least(greatest(p_limit, 0), 32))
                    UNION ALL
                    (SELECT d.id, d.account_id, d.next_attempt_at FROM public.notification_email_deliveries d
                     WHERE d.state = 'RetryPending' AND d.next_attempt_at <= p_clock AND d.due_at <= p_due
                     ORDER BY d.next_attempt_at, d.id LIMIT least(greatest(p_limit, 0), 32))
                    UNION ALL
                    (SELECT d.id, d.account_id, d.due_at FROM public.notification_email_deliveries d
                     WHERE d.state = 'Pending' AND d.due_at <= p_due
                     ORDER BY d.due_at, d.id LIMIT least(greatest(p_limit, 0), 32))
                ) c
                WHERE coalesce(public.notification_planner_context(NULL)
                    AND current_setting('app.notice_email_worker', true) = 'on', false)
                ORDER BY c.ready_at, c.id
                LIMIT least(greatest(p_limit, 0), 32)
            $$;
            REVOKE ALL ON FUNCTION public.due_notice_email_candidates(timestamptz, timestamptz, integer) FROM PUBLIC;

            CREATE POLICY lease_email_delivery ON public.notification_email_deliveries FOR UPDATE
                USING (current_setting('app.notice_email_worker', true) = 'on'
                    AND state IN ('Pending','Leased','Sending','RetryPending')
                    AND public.notification_planner_context(account_id))
                WITH CHECK (current_setting('app.notice_email_worker', true) = 'on'
                    AND state <> 'Pending'
                    AND public.notification_planner_context(account_id));

            CREATE POLICY record_email_event ON public.notification_email_events FOR INSERT
                WITH CHECK (current_setting('app.notice_email_worker', true) = 'on'
                    AND public.notification_planner_context(account_id)
                    AND EXISTS (SELECT FROM public.notification_email_deliveries d
                        WHERE d.id = notification_email_events.delivery_id
                            AND d.account_id = notification_email_events.account_id
                            AND d.state = notification_email_events.state
                            AND d.attempts = notification_email_events.attempt
                            AND d.xmin = pg_current_xact_id()::xid));

            DROP TRIGGER notice_email_history ON public.notification_email_deliveries;
            DROP FUNCTION public.record_notice_email_event();
            DROP FUNCTION public.next_notice_email(timestamptz, timestamptz);
            DROP FUNCTION public.advance_notice_email(uuid, uuid, uuid, text, text, timestamptz);
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
