using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261212135408_IndexBillingDelegationReplay : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_merchant_billing_delegation_uses_replay_id",
            table: "merchant_billing_delegation_uses",
            column: "replay_id");

        // The unique constraint on the same four columns retains its backing index.
        migrationBuilder.DropIndex(
            name: "paid_slot_handoffs_term",
            table: "paid_slot_handoffs");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "paid_slot_handoffs_term",
            table: "paid_slot_handoffs",
            columns: new[] { "account_id", "term_id", "slot_origin_shop_id", "slot_generation" });

        migrationBuilder.DropIndex(
            name: "ix_merchant_billing_delegation_uses_replay_id",
            table: "merchant_billing_delegation_uses");
    }
}
