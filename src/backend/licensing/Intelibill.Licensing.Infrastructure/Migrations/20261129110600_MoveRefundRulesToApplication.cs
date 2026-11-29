using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the refund triggers whose rules the refund handlers and stores now own. <c>CreateRefundRequestHandler</c>
/// builds a request only from the verified payment confirmation it names. <c>ApproveRefundHandler</c> approves under
/// live Billing authority and recent MFA, holding the billing account fence and then the original payment's receipt
/// lock, and copies the request's payment pin, the next receipt revision, the remaining refundable amount and the
/// funded term's next revision, dates and named shops from reads made under those locks. The forced-RLS insert
/// policies on <c>refund_approvals</c> and <c>refund_access_decisions</c> keep requiring the live provider scope.
/// An approval must still have its access decision when its transaction commits; a deferrable composite foreign key
/// states that instead of a constraint trigger.
/// </summary>
public partial class MoveRefundRulesToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.refund_access_decisions ADD CONSTRAINT refund_access_decision_request
                UNIQUE (account_id, approval_id, refund_request_id);
            ALTER TABLE public.refund_approvals ADD CONSTRAINT refund_approval_decided
                FOREIGN KEY (account_id, approval_id, refund_request_id)
                REFERENCES public.refund_access_decisions (account_id, approval_id, refund_request_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER refund_approval_complete ON public.refund_approvals;
            DROP FUNCTION public.require_refund_access_decision();

            DROP TRIGGER refund_approval_guard ON public.refund_approvals;
            DROP FUNCTION public.guard_refund_approval();
            DROP TRIGGER refund_access_decision_guard ON public.refund_access_decisions;
            DROP FUNCTION public.guard_refund_access_decision();
            DROP TRIGGER refund_request_guard ON public.refund_requests;
            DROP FUNCTION public.guard_refund_request();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
