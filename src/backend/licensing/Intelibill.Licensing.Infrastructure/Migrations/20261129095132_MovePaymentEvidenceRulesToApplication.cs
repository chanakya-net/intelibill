using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the payment evidence triggers whose rules the payment handlers and stores now own: attempts, verified
/// payments, confirmations and manual receipts match their accepted order and pinned attempt, review cases match
/// their source, reviewed recoveries fulfil the case's own receipt, and provider selections advance by one audited
/// revision. A manual receipt that names a term must still be fulfilled for that term in the same transaction; a
/// deferrable composite foreign key states that instead of a constraint trigger.
/// </summary>
public partial class MovePaymentEvidenceRulesToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.payment_fulfilments ADD CONSTRAINT payment_fulfilment_manual_receipt_term
                UNIQUE (account_id, order_id, manual_receipt_id, term_id);
            ALTER TABLE public.manual_payment_receipts ADD CONSTRAINT manual_receipt_term_fulfilled
                FOREIGN KEY (account_id, order_id, receipt_id, term_id)
                REFERENCES public.payment_fulfilments (account_id, order_id, manual_receipt_id, term_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER manual_receipt_complete ON public.manual_payment_receipts;
            DROP FUNCTION public.require_complete_manual_payment_receipt();

            DROP TRIGGER guard_payment_attempt ON public.payment_attempts;
            DROP FUNCTION public.guard_payment_attempt();
            DROP TRIGGER guard_verified_payment ON public.verified_payments;
            DROP FUNCTION public.guard_verified_payment();
            DROP TRIGGER guard_confirmation ON public.payment_confirmations;
            DROP FUNCTION public.guard_payment_confirmation();
            DROP TRIGGER guard_manual_payment_receipt ON public.manual_payment_receipts;
            DROP FUNCTION public.guard_manual_payment_receipt();
            DROP TRIGGER guard_unmatched_payment_source ON public.unmatched_payments;
            DROP FUNCTION public.guard_unmatched_payment_source();
            DROP TRIGGER require_payment_review_recovery ON public.payment_review_decisions;
            DROP FUNCTION public.require_payment_review_recovery();
            DROP TRIGGER guard_selection ON public.payment_provider_routing;
            DROP FUNCTION public.guard_payment_provider_selection();
            """);

    /// <summary>Rolling back to an earlier migration passes through here, so it restores the baseline objects exactly.</summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.manual_payment_receipts DROP CONSTRAINT manual_receipt_term_fulfilled;
            ALTER TABLE public.payment_fulfilments DROP CONSTRAINT payment_fulfilment_manual_receipt_term;
            """);
        migrationBuilder.Sql(RestoreBaselineTriggers);
    }
}
