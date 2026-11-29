using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// The payment store now queues a new attempt's pending reconciliation row itself, in the attempt's transaction, so the
/// <c>SECURITY DEFINER</c> trigger that wrote it is dropped. The runtime role may insert only a fresh, unleased row for
/// an attempt that its own transaction created on the billing account in scope.
/// </summary>
public partial class QueuePendingPaymentsInApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE POLICY attempt_queue ON public.pending_payment_attempts FOR INSERT WITH CHECK (
                account_id = nullif(current_setting('app.billing_account_id', true), '')::uuid
                AND NOT completed AND attempts = 0 AND lease_token IS NULL AND lease_expires_at IS NULL
                AND EXISTS (SELECT FROM public.payment_attempts a
                    WHERE a.account_id = pending_payment_attempts.account_id
                        AND a.attempt_id = pending_payment_attempts.attempt_id
                        AND a.xmin = pg_current_xact_id()::xid));

            DROP TRIGGER queue_pending_payment ON public.payment_attempts;
            DROP FUNCTION public.queue_pending_payment();
            """);

    /// <summary>Rolling back to an earlier migration passes through here, so it restores the baseline objects exactly.</summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP POLICY attempt_queue ON public.pending_payment_attempts;");
        migrationBuilder.Sql(RestoreBaselineTriggers);
    }
}
