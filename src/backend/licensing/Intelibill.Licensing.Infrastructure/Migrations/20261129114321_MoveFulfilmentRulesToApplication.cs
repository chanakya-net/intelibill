using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the payment fulfilment triggers whose rules the fulfilment writers now own, all under the billing-account
/// lock. <c>PaidShopLinks</c> takes each shop's coverage lock, writes every paid shop link with the coverage it
/// carries (prior link, roster handoff or applied replacement) and refuses a shop that
/// <c>PaidShopCoveragePolicy</c> or an overlapping paid coverage rules out; a slot consent writes its link from the
/// applied assignment. <c>PaymentFulfilmentCompletenessPolicy</c> checks a written fulfilment against its order,
/// money source, fresh start and prior term before anything is published, which also covers the renewal's quoted
/// term. Converted trials are checked by <c>PaymentTrialConversionPolicy</c>, a slot handoff by
/// <c>PaidSlotHandoffPolicy</c> under both shops' coverage locks; fresh starts and restoration holds copy the
/// account head they read under lock. <c>complete_fresh_start</c> had no other caller.
/// </summary>
public partial class MoveFulfilmentRulesToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER guard_payment_fulfilment_shop ON public.payment_fulfilment_shops;
            DROP FUNCTION public.guard_payment_fulfilment_shop();
            DROP TRIGGER guard_paid_fresh_start ON public.paid_fresh_starts;
            DROP FUNCTION public.guard_paid_fresh_start();
            DROP TRIGGER guard_paid_slot_handoff ON public.paid_slot_handoffs;
            DROP FUNCTION public.guard_paid_slot_handoff();
            DROP TRIGGER guard_payment_fulfilment_renewal ON public.payment_fulfilments;
            DROP FUNCTION public.guard_payment_fulfilment_renewal();
            DROP TRIGGER guard_payment_restoration_hold ON public.payment_restoration_holds;
            DROP FUNCTION public.guard_payment_restoration_hold();
            DROP TRIGGER guard_payment_trial_conversion ON public.payment_trial_conversions;
            DROP FUNCTION public.guard_payment_trial_conversion();
            DROP TRIGGER payment_fulfilment_complete ON public.payment_fulfilments;
            DROP FUNCTION public.require_complete_payment_fulfilment();
            DROP FUNCTION public.complete_fresh_start(public.payment_fulfilments);
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
