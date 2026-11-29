using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <summary>
/// Drops the deferred disposition, source-disposition and batch-quarantine checks. <c>BatchDispositionService</c> is
/// the only writer of roots, children and the quarantined quantity, and checks each rule under the batch lock it
/// holds until commit: a held source line freezes on its own root only (<c>IQuarantineSource.FreezeDisposition</c>),
/// a child copies its root (<c>BatchDispositionChange.Consume</c>), movements must be the held goods' own effect,
/// and every staged change must leave the quarantined quantity equal to the open holds. The evidence triggers
/// (<c>expiry_reject_revision_mutation</c>, <c>expiry_protect_source_disposition</c>,
/// <c>expiry_protect_disposal_adjustment</c>, <c>expiry_reject_sale_evidence_mutation</c>) stay.
/// </summary>
public partial class MoveExpiryDispositionChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER batch_disposition_conservation ON public.batch_disposition_changes;
            DROP TRIGGER inventory_batches_quarantine_conservation ON public.inventory_batches;
            DROP TRIGGER sale_cancellation_lines_disposition_source ON public.sale_cancellation_lines;
            DROP TRIGGER sale_return_items_disposition_source ON public.sale_return_items;
            DROP FUNCTION public.expiry_validate_disposition();
            DROP FUNCTION public.expiry_validate_batch_quarantine();
            DROP FUNCTION public.expiry_validate_source_disposition();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
