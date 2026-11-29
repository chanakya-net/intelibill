using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the trial, trial extension and complimentary grant triggers whose rules the handlers own under the
/// billing-account lock: <c>StartTrialHandler</c> refuses a shop that ever had paid coverage;
/// <c>ExtendTrialHandler</c> takes the shop's trial lock and continues the account's unconverted trial from its
/// current end at the next version; both grant writers take each named shop's coverage lock and apply
/// <c>ComplimentaryGrantShopPolicy</c>; a restoration grant's adjustment is written from the paid term read under the
/// lock. "Must exist by commit" rules become deferrable foreign keys: an extension has its receipt, a grant has its
/// receipt, and a receipt that names a payment order has its service restoration adjustment.
/// </summary>
public partial class MoveTrialAndGrantChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.trial_extension_receipts ADD CONSTRAINT trial_extension_receipt_extension
                UNIQUE (extension_id, account_id, shop_id);
            ALTER TABLE public.trial_extensions ADD CONSTRAINT trial_extension_receipted
                FOREIGN KEY (extension_id, account_id, shop_id)
                REFERENCES public.trial_extension_receipts (extension_id, account_id, shop_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER trial_extension_receipt ON public.trial_extensions;
            DROP FUNCTION public.require_trial_extension_receipt();

            ALTER TABLE public.complimentary_grants ADD CONSTRAINT complimentary_grant_receipted
                FOREIGN KEY (grant_id) REFERENCES public.complimentary_grant_receipts (grant_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER complimentary_grant_complete ON public.complimentary_grants;
            DROP FUNCTION public.require_complete_complimentary_grant();

            ALTER TABLE public.service_restoration_adjustments ADD CONSTRAINT service_restoration_adjustment_order
                UNIQUE (grant_id, account_id, order_id);
            ALTER TABLE public.complimentary_grant_receipts ADD CONSTRAINT restoration_grant_adjusted
                FOREIGN KEY (grant_id, account_id, payment_order_id)
                REFERENCES public.service_restoration_adjustments (grant_id, account_id, order_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER require_service_restoration_adjustment ON public.complimentary_grant_receipts;
            DROP FUNCTION public.require_service_restoration_adjustment();

            DROP TRIGGER guard_trial_against_paid_coverage ON public.trial_history;
            DROP FUNCTION public.guard_trial_against_paid_coverage();
            DROP TRIGGER trial_extension_chain ON public.trial_extensions;
            DROP FUNCTION public.guard_trial_extension();
            DROP TRIGGER refuse_converted_trial_extension ON public.trial_extensions;
            DROP FUNCTION public.refuse_converted_trial_extension();
            DROP TRIGGER guard_complimentary_grant_shop ON public.complimentary_grant_shops;
            DROP FUNCTION public.guard_complimentary_grant_shop();
            DROP TRIGGER guard_service_restoration_adjustment ON public.service_restoration_adjustments;
            DROP FUNCTION public.guard_service_restoration_adjustment();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
