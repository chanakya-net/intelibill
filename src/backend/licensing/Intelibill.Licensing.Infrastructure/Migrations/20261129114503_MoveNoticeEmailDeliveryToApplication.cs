using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// <c>NotificationEmailDeliveryPolicy</c> now decides every notice email claim and transition, and the delivery store
/// writes the change and its history event in one transaction, so the claim and advance functions and the
/// <c>SECURITY DEFINER</c> history trigger are dropped. The runtime role, only while the email worker and planner
/// context are on and no other scope is set, may: see due deliveries across accounts and lock them for a claim; change
/// a delivery that has no outcome yet, of the billing account in scope only, never back to <c>Pending</c>; and record a
/// history event only for a delivery of that account that its own transaction changed, with the delivery's new state
/// and attempt. The <c>refuse_notification_evidence_mutation</c> triggers stay.
/// </summary>
public partial class MoveNoticeEmailDeliveryToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE POLICY discover_due_email_delivery ON public.notification_email_deliveries FOR SELECT
                USING (current_setting('app.notice_email_worker', true) = 'on'
                    AND public.notification_planner_context(NULL)
                    AND state IN ('Pending','Leased','Sending','RetryPending'));

            CREATE POLICY lease_email_delivery ON public.notification_email_deliveries FOR UPDATE
                USING (current_setting('app.notice_email_worker', true) = 'on'
                    AND state IN ('Pending','Leased','Sending','RetryPending')
                    AND (public.notification_planner_context(NULL) OR public.notification_planner_context(account_id)))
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
