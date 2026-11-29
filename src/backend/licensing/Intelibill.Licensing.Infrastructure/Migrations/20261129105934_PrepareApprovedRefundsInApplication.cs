using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// The refund approval store now writes the work that settles an approved refund itself, in the approval's
/// transaction, so the <c>SECURITY DEFINER</c> trigger that wrote it is dropped. The runtime role may insert only: the
/// applied disposition of a manual payment's access decision created by its own transaction; the provider refund
/// attempt of an online approval and decision created by its own transaction, copying that approval's pin and amounts
/// and the original payment's provider references; and a fresh, unleased refund work row for such an attempt, due at
/// its approval instant.
/// </summary>
public partial class PrepareApprovedRefundsInApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE POLICY manual_decision_application ON public.refund_applications FOR INSERT WITH CHECK (
                account_id = nullif(current_setting('app.billing_account_id', true), '')::uuid
                AND disposition = 'Applied'
                AND EXISTS (SELECT FROM public.refund_access_decisions d
                    JOIN public.refund_approvals a USING (account_id, approval_id)
                    WHERE d.account_id = refund_applications.account_id
                        AND d.decision_id = refund_applications.decision_id
                        AND d.decided_at = refund_applications.observed_at
                        AND a.attempt_id IS NULL AND a.manual_receipt_id IS NOT NULL
                        AND d.xmin = pg_current_xact_id()::xid));

            CREATE POLICY approval_attempt ON public.refund_attempts FOR INSERT WITH CHECK (
                account_id = nullif(current_setting('app.billing_account_id', true), '')::uuid
                AND EXISTS (SELECT FROM public.refund_approvals a
                    JOIN public.refund_access_decisions d USING (account_id, approval_id)
                    JOIN public.verified_payments v ON v.account_id = a.account_id AND v.order_id = a.order_id
                        AND v.attempt_id = a.attempt_id
                    JOIN public.payment_attempt_sessions s ON s.account_id = a.account_id AND s.attempt_id = a.attempt_id
                    WHERE a.account_id = refund_attempts.account_id
                        AND a.reservation_id = refund_attempts.reservation_id
                        AND a.approval_id = refund_attempts.approval_id
                        AND d.decision_id = refund_attempts.decision_id
                        AND (a.refund_request_id, a.confirmation_id, a.order_id, a.attempt_id, a.provider_id,
                            a.provider_account_id, a.environment, a.configuration_version, a.amount_paise, a.currency,
                            a.payment_amount_paise)
                            = (refund_attempts.refund_request_id, refund_attempts.confirmation_id,
                                refund_attempts.order_id, refund_attempts.attempt_id, refund_attempts.provider_id,
                                refund_attempts.provider_account_id, refund_attempts.environment,
                                refund_attempts.configuration_version, refund_attempts.amount_paise,
                                refund_attempts.currency, refund_attempts.payment_amount_paise)
                        AND v.provider_payment_reference = refund_attempts.payment_reference
                        AND s.provider_order_reference = refund_attempts.order_reference
                        AND d.xmin = pg_current_xact_id()::xid));

            CREATE POLICY attempt_work ON public.refund_work FOR INSERT WITH CHECK (
                token IS NULL AND lease_until IS NULL AND state = 'Reserved' AND checks = 0 AND NOT wake_pending
                AND refund_reference IS NULL AND candidate_reference IS NULL AND last_check IS NULL AND reason IS NULL
                AND EXISTS (SELECT FROM public.refund_attempts r
                    JOIN public.refund_approvals a ON a.reservation_id = r.reservation_id AND a.account_id = r.account_id
                    WHERE r.reservation_id = refund_work.reservation_id
                        AND r.account_id = nullif(current_setting('app.billing_account_id', true), '')::uuid
                        AND a.decided_at = refund_work.due_at
                        AND r.xmin = pg_current_xact_id()::xid));

            DROP TRIGGER prepare_approved_refund ON public.refund_access_decisions;
            DROP FUNCTION public.prepare_approved_refund();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
