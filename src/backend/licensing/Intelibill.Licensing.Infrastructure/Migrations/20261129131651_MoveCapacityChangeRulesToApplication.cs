using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the capacity-change and cancellation triggers whose rules the writers now own under the billing-account lock.
/// <c>CapacityChangeQuoteEvidence</c> and <c>CapacityReductionEvidence</c> check a quote, preview or schedule against
/// the source its header, snapshot and shop rows are written from, and the stores write each shop only while it is
/// still affiliated; <c>ScheduledReductionLifecycle</c> and guarded updates own the reduction and increase state
/// changes; <c>SubscriptionCancellationEvidence</c> and the cancellation store own the paid boundary, scope and
/// withdrawal chain. A quote, preview or schedule shop row must name its header with the same replay id at commit: a
/// deferrable composite foreign key states that instead of each seal trigger, and the insert policies already require
/// that delegation use to be consumed in the writing transaction. The same-transaction (xmin) check is dropped (D2).
/// </summary>
public partial class MoveCapacityChangeRulesToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.capacity_change_quotes ADD CONSTRAINT capacity_change_quotes_quote_replay_key
                UNIQUE (account_id, quote_id, replay_id);
            ALTER TABLE public.capacity_change_quote_shops DROP CONSTRAINT capacity_change_quote_shops_account_id_quote_id_fkey;
            ALTER TABLE public.capacity_change_quote_shops ADD CONSTRAINT capacity_change_quote_shops_quote_replay_fkey
                FOREIGN KEY (account_id, quote_id, replay_id)
                REFERENCES public.capacity_change_quotes (account_id, quote_id, replay_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER capacity_quote_shop_sealed ON public.capacity_change_quote_shops;
            DROP FUNCTION public.require_capacity_quote_seal();

            ALTER TABLE public.capacity_reduction_previews ADD CONSTRAINT capacity_reduction_previews_preview_replay_key
                UNIQUE (account_id, preview_id, replay_id);
            ALTER TABLE public.capacity_reduction_preview_shops
                DROP CONSTRAINT capacity_reduction_preview_shops_account_id_preview_id_fkey;
            ALTER TABLE public.capacity_reduction_preview_shops ADD CONSTRAINT capacity_reduction_preview_shops_preview_replay_fkey
                FOREIGN KEY (account_id, preview_id, replay_id)
                REFERENCES public.capacity_reduction_previews (account_id, preview_id, replay_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER reduction_preview_shop_sealed ON public.capacity_reduction_preview_shops;
            DROP FUNCTION public.require_reduction_preview_seal();

            ALTER TABLE public.scheduled_capacity_reductions ADD CONSTRAINT scheduled_capacity_reductions_schedule_replay_key
                UNIQUE (account_id, schedule_id, replay_id);
            ALTER TABLE public.scheduled_capacity_reduction_shops
                DROP CONSTRAINT scheduled_capacity_reduction_shops_account_id_schedule_id_fkey;
            ALTER TABLE public.scheduled_capacity_reduction_shops
                ADD CONSTRAINT scheduled_capacity_reduction_shops_schedule_replay_fkey
                FOREIGN KEY (account_id, schedule_id, replay_id)
                REFERENCES public.scheduled_capacity_reductions (account_id, schedule_id, replay_id)
                DEFERRABLE INITIALLY DEFERRED;
            DROP TRIGGER scheduled_reduction_shop_sealed ON public.scheduled_capacity_reduction_shops;
            DROP FUNCTION public.require_scheduled_reduction_seal();

            DROP TRIGGER guard_capacity_increase ON public.capacity_increases;
            DROP FUNCTION public.guard_capacity_increase();
            DROP TRIGGER capacity_quote_guard ON public.capacity_change_quotes;
            DROP FUNCTION public.guard_capacity_quote();
            DROP TRIGGER capacity_quote_shop_guard ON public.capacity_change_quote_shops;
            DROP FUNCTION public.guard_capacity_quote_shop();
            DROP TRIGGER reduction_preview_guard ON public.capacity_reduction_previews;
            DROP FUNCTION public.guard_reduction_preview();
            DROP TRIGGER reduction_preview_shop_guard ON public.capacity_reduction_preview_shops;
            DROP FUNCTION public.guard_reduction_preview_shop();
            DROP TRIGGER scheduled_reduction_guard ON public.scheduled_capacity_reductions;
            DROP FUNCTION public.guard_scheduled_reduction();
            DROP TRIGGER scheduled_reduction_shop_guard ON public.scheduled_capacity_reduction_shops;
            DROP FUNCTION public.guard_scheduled_reduction_shop();
            DROP TRIGGER require_cancellation_evidence ON public.scheduled_subscription_changes;
            DROP FUNCTION public.guard_subscription_cancellation();
            DROP TRIGGER require_cancellation_shop ON public.scheduled_subscription_change_shops;
            DROP FUNCTION public.guard_subscription_cancellation_shop();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
