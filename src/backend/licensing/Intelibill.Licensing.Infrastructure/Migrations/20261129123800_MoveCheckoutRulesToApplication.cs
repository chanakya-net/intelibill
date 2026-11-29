using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the checkout order triggers whose rules the checkout writers now own under the billing-account lock.
/// <c>CheckoutOrderEvidence</c> checks a quote against the source its header, snapshot, shop rows and trial sources
/// are written from; <c>CheckoutOrderStore.SaveAsync</c> writes each shop and frozen trial only while it is still
/// current; acceptances are written from the live membership row, the consumed delegation and the retained quote.
/// A shop row must name its order's header with the same replay id at commit: a deferrable composite foreign key
/// states that instead of the seal trigger, and the <c>checkout_insert</c> policy already requires that delegation
/// use to be consumed in the writing transaction. The same-transaction (xmin) check itself is dropped (D2).
/// </summary>
public partial class MoveCheckoutRulesToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.checkout_orders ADD CONSTRAINT checkout_orders_order_replay_key
                UNIQUE (account_id, order_id, replay_id);
            ALTER TABLE public.checkout_order_shops DROP CONSTRAINT checkout_order_shops_account_id_order_id_fkey;
            ALTER TABLE public.checkout_order_shops ADD CONSTRAINT checkout_order_shops_order_replay_fkey
                FOREIGN KEY (account_id, order_id, replay_id)
                REFERENCES public.checkout_orders (account_id, order_id, replay_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER checkout_shop_sealed ON public.checkout_order_shops;
            DROP FUNCTION public.require_checkout_shop_seal();

            DROP TRIGGER checkout_order_guard ON public.checkout_orders;
            DROP FUNCTION public.guard_checkout_order();
            DROP TRIGGER require_checkout_trial_sources ON public.checkout_orders;
            DROP FUNCTION public.require_checkout_trial_sources();
            DROP TRIGGER checkout_shop_guard ON public.checkout_order_shops;
            DROP FUNCTION public.guard_checkout_shop();
            DROP TRIGGER guard_checkout_trial_source ON public.checkout_trial_sources;
            DROP FUNCTION public.guard_checkout_trial_source();
            DROP TRIGGER checkout_acceptance_guard ON public.checkout_order_acceptances;
            DROP FUNCTION public.guard_checkout_acceptance();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
