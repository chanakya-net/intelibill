using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

public partial class InventoryCostBasis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "inventory_cost_basis",
            table: "shops",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<DateOnly>(
            name: "inventory_cost_basis_since",
            table: "shops",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "recoverable_tax_per_unit",
            table: "inventory_batches",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "new_recoverable_tax_per_unit",
            table: "batch_price_revisions",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "previous_recoverable_tax_per_unit",
            table: "batch_price_revisions",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "supplier_bill_id",
            table: "batch_price_revisions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_batch_price_revisions_supplier_bill_id",
            table: "batch_price_revisions",
            column: "supplier_bill_id");

        migrationBuilder.AddForeignKey(
            name: "fk_batch_price_revisions_supplier_bills_supplier_bill_id",
            table: "batch_price_revisions",
            column: "supplier_bill_id",
            principalTable: "supplier_bills",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_batch_price_revisions_supplier_bills_supplier_bill_id",
            table: "batch_price_revisions");

        migrationBuilder.DropIndex(
            name: "ix_batch_price_revisions_supplier_bill_id",
            table: "batch_price_revisions");

        migrationBuilder.DropColumn(
            name: "inventory_cost_basis",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "inventory_cost_basis_since",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "recoverable_tax_per_unit",
            table: "inventory_batches");

        migrationBuilder.DropColumn(
            name: "new_recoverable_tax_per_unit",
            table: "batch_price_revisions");

        migrationBuilder.DropColumn(
            name: "previous_recoverable_tax_per_unit",
            table: "batch_price_revisions");

        migrationBuilder.DropColumn(
            name: "supplier_bill_id",
            table: "batch_price_revisions");
    }
}
