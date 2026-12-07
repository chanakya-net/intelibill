using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class GstCreditNotes : Migration
{
    private static readonly string[] CreditNoteNumberColumns =
    [
        "shop_id",
        "credit_note_fiscal_year_start",
        "credit_note_number",
    ];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "credit_note_series_code",
            table: "shops",
            type: "character varying(4)",
            maxLength: 4,
            nullable: false,
            defaultValue: "CN");

        migrationBuilder.AddColumn<string>(
            name: "credit_note_document",
            table: "sale_returns",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "credit_note_fiscal_year_start",
            table: "sale_returns",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "credit_note_number",
            table: "sale_returns",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "credit_note_return_period",
            table: "sale_returns",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "credit_note_status",
            table: "sale_returns",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "document_nature",
            table: "invoice_sequences",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "Invoice");

        migrationBuilder.CreateIndex(
            name: "ux_sale_returns_shop_fy_credit_note_number",
            table: "sale_returns",
            columns: CreditNoteNumberColumns,
            unique: true,
            filter: "credit_note_number IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_sale_returns_gst_credit_note",
            table: "sale_returns",
            sql: "(credit_note_number IS NULL AND credit_note_fiscal_year_start IS NULL "
                + "AND credit_note_document IS NULL AND credit_note_status IS NULL AND credit_note_return_period IS NULL) "
                + "OR (credit_note_number IS NOT NULL AND credit_note_fiscal_year_start IS NOT NULL "
                + "AND credit_note_document IS NOT NULL AND credit_note_status IN ('Issued', 'Cancelled') "
                + "AND credit_note_return_period IS NOT NULL AND credit_note_return_period % 100 BETWEEN 1 AND 12 "
                + "AND credit_note_return_period >= 201707)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences",
            sql: "document_nature IN ('Invoice', 'CreditNote')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_sale_returns_shop_fy_credit_note_number",
            table: "sale_returns");

        migrationBuilder.DropCheckConstraint(
            name: "ck_sale_returns_gst_credit_note",
            table: "sale_returns");

        migrationBuilder.DropCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences");

        migrationBuilder.DropColumn(
            name: "credit_note_series_code",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "credit_note_document",
            table: "sale_returns");

        migrationBuilder.DropColumn(
            name: "credit_note_fiscal_year_start",
            table: "sale_returns");

        migrationBuilder.DropColumn(
            name: "credit_note_number",
            table: "sale_returns");

        migrationBuilder.DropColumn(
            name: "credit_note_return_period",
            table: "sale_returns");

        migrationBuilder.DropColumn(
            name: "credit_note_status",
            table: "sale_returns");

        migrationBuilder.DropColumn(
            name: "document_nature",
            table: "invoice_sequences");
    }
}
