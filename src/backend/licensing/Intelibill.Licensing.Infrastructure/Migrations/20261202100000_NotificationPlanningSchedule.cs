using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261202100000_NotificationPlanningSchedule")]
public sealed class NotificationPlanningScheduleMigration : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.notification_planning_schedule (
            account_id uuid PRIMARY KEY,
            change_pending boolean NOT NULL,
            plan_at timestamp with time zone,
            revision bigint NOT NULL DEFAULT 1,
            CONSTRAINT notification_planning_schedule_has_work CHECK (change_pending OR plan_at IS NOT NULL));
        CREATE INDEX notification_planning_schedule_pending ON public.notification_planning_schedule (account_id)
            WHERE change_pending;
        CREATE INDEX notification_planning_schedule_due ON public.notification_planning_schedule (plan_at)
            WHERE NOT change_pending;
        ALTER TABLE public.notification_planning_schedule ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.notification_planning_schedule FORCE ROW LEVEL SECURITY;
        CREATE POLICY change_writer ON public.notification_planning_schedule USING(
            current_setting('app.billing_change_writer',true)='on' AND
            account_id::text=ANY(string_to_array(current_setting('app.billing_changed_accounts',true),',')));
        -- Inline, not notification_planner_context(): every billing commit inserts here, and a writer that may not
        -- execute that function would be refused when PostgreSQL evaluates this policy beside change_writer.
        CREATE POLICY planner ON public.notification_planning_schedule USING(
            current_setting('app.notification_planner',true)='on' AND
            nullif(current_setting('app.billing_account_id',true),'') IS NULL AND
            nullif(current_setting('app.billing_actor_id',true),'') IS NULL);
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE public.notification_planning_schedule;");
#pragma warning restore CA1062
}
