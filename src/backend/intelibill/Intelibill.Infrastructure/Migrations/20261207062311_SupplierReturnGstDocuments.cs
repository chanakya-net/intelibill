using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261207062311_SupplierReturnGstDocuments")]
public partial class SupplierReturnGstDocuments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences");

        migrationBuilder.AddColumn<string>(
            name: "debit_note_document",
            table: "supplier_returns",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences",
            sql: "document_nature IN ('Invoice', 'CreditNote', 'DebitNote')");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences");

        migrationBuilder.DropColumn(
            name: "debit_note_document",
            table: "supplier_returns");

        migrationBuilder.AddCheckConstraint(
            name: "ck_invoice_sequences_document_nature",
            table: "invoice_sequences",
            sql: "document_nature IN ('Invoice', 'CreditNote')");
    }
}
