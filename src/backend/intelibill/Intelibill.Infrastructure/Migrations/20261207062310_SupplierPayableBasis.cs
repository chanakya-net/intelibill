using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261207062310_SupplierPayableBasis")]
public partial class SupplierPayableBasis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_supplier_ledger_entries_batch_by_type",
            table: "supplier_ledger_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_purchase_receipt_reversals_amounts",
            table: "purchase_receipt_reversals");

        migrationBuilder.AlterColumn<decimal>(
            name: "amount",
            table: "supplier_ledger_entries",
            type: "numeric(14,2)",
            precision: 14,
            scale: 2,
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "numeric(10,2)",
            oldPrecision: 10,
            oldScale: 2);

        migrationBuilder.AddColumn<Guid>(
            name: "supplier_bill_id",
            table: "supplier_ledger_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "supplier_payable_basis",
            table: "shops",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<DateOnly>(
            name: "supplier_payable_basis_since",
            table: "shops",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "payable_basis",
            table: "purchase_receipt_values",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<int>(
            name: "payable_basis",
            table: "purchase_receipt_reversals",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AlterColumn<Guid>(
            name: "supplier_ledger_entry_id",
            table: "purchase_receipt_cost_adjustments",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.CreateIndex(
            name: "ix_supplier_ledger_entries_supplier_bill_id",
            table: "supplier_ledger_entries",
            column: "supplier_bill_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_supplier_ledger_entries_batch_by_type",
            table: "supplier_ledger_entries",
            sql: "(entry_type IN ('GOODS_RECEIVED', 'COST_ADJUSTED', 'SUPPLIER_RETURN_CREDIT') AND batch_id IS NOT NULL)\nOR (entry_type IN ('PAYMENT_MADE', 'RECORD_ADJUSTED', 'BILL_RECORDED', 'BILL_VOIDED') AND batch_id IS NULL)\nOR entry_type = 'REVERSAL'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_supplier_ledger_entries_bill",
            table: "supplier_ledger_entries",
            sql: "(entry_type IN ('BILL_RECORDED', 'BILL_VOIDED')) = (supplier_bill_id IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_purchase_receipt_reversals_amounts",
            table: "purchase_receipt_reversals",
            sql: "quantity > 0 AND effective_amount >= 0 AND ((payable_basis = 1 AND effective_amount > 0) = (supplier_ledger_entry_id IS NOT NULL))");

        migrationBuilder.AddForeignKey(
            name: "fk_supplier_ledger_entries_supplier_bills_supplier_bill_id",
            table: "supplier_ledger_entries",
            column: "supplier_bill_id",
            principalTable: "supplier_bills",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_supplier_ledger_entries_supplier_bills_supplier_bill_id",
            table: "supplier_ledger_entries");

        migrationBuilder.DropIndex(
            name: "ix_supplier_ledger_entries_supplier_bill_id",
            table: "supplier_ledger_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_supplier_ledger_entries_batch_by_type",
            table: "supplier_ledger_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_supplier_ledger_entries_bill",
            table: "supplier_ledger_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_purchase_receipt_reversals_amounts",
            table: "purchase_receipt_reversals");

        migrationBuilder.DropColumn(
            name: "supplier_bill_id",
            table: "supplier_ledger_entries");

        migrationBuilder.DropColumn(
            name: "supplier_payable_basis",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "supplier_payable_basis_since",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "payable_basis",
            table: "purchase_receipt_values");

        migrationBuilder.DropColumn(
            name: "payable_basis",
            table: "purchase_receipt_reversals");

        migrationBuilder.AlterColumn<decimal>(
            name: "amount",
            table: "supplier_ledger_entries",
            type: "numeric(10,2)",
            precision: 10,
            scale: 2,
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "numeric(14,2)",
            oldPrecision: 14,
            oldScale: 2);

        migrationBuilder.AlterColumn<Guid>(
            name: "supplier_ledger_entry_id",
            table: "purchase_receipt_cost_adjustments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_supplier_ledger_entries_batch_by_type",
            table: "supplier_ledger_entries",
            sql: "((entry_type IN ('GOODS_RECEIVED', 'COST_ADJUSTED', 'SUPPLIER_RETURN_CREDIT') AND batch_id IS NOT NULL) OR (entry_type IN ('PAYMENT_MADE', 'RECORD_ADJUSTED') AND batch_id IS NULL) OR (entry_type = 'REVERSAL'))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_purchase_receipt_reversals_amounts",
            table: "purchase_receipt_reversals",
            sql: "quantity > 0 AND effective_amount >= 0 AND ((effective_amount = 0 AND supplier_ledger_entry_id IS NULL) OR (effective_amount > 0 AND supplier_ledger_entry_id IS NOT NULL))");
    }
}
