using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class SupplierBillDocumentIdentity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_supplier_bills_document",
            table: "supplier_bills");

        migrationBuilder.AddColumn<string>(
            name: "supplier_document_identity",
            table: "supplier_bills",
            type: "character varying(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "");

        BackfillDocumentIdentity(migrationBuilder);

        migrationBuilder.CreateIndex(
            name: "ux_supplier_bills_document",
            table: "supplier_bills",
            columns: new[] { "shop_id", "supplier_id", "fiscal_year_start", "document_type", "supplier_document_identity" },
            unique: true,
            filter: "status = 'RECORDED'");
    }

    private static void BackfillDocumentIdentity(MigrationBuilder migrationBuilder)
    {
        // Mirrors SupplierDocumentNumber.Identity. The schema owner needs to see every bill during this data migration.
        migrationBuilder.Sql("""
            ALTER TABLE supplier_bills NO FORCE ROW LEVEL SECURITY;

            UPDATE supplier_bills
            SET supplier_document_identity = upper(regexp_replace(
                btrim(regexp_replace(btrim(supplier_document_number), '[\s/\\.\-_]+', '-', 'g'), '-'),
                '(?<![0-9])0+(?=[0-9])', '', 'g'));

            ALTER TABLE supplier_bills FORCE ROW LEVEL SECURITY;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_supplier_bills_document",
            table: "supplier_bills");

        migrationBuilder.DropColumn(
            name: "supplier_document_identity",
            table: "supplier_bills");

        migrationBuilder.CreateIndex(
            name: "ux_supplier_bills_document",
            table: "supplier_bills",
            columns: new[] { "shop_id", "supplier_id", "fiscal_year_start", "document_type", "supplier_document_number_key" },
            unique: true,
            filter: "status = 'RECORDED'");
    }
}
