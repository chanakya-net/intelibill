using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Replaces the billing document supersession trigger with a composite foreign key. A superseding version must name a
/// predecessor in the same account, order, document and kind whose version number is exactly one lower; the generated
/// <c>supersedes_version_number</c> column carries that lower number, and the key is skipped for version 1, which names
/// no predecessor. <c>SupersedeBillingDocumentHandler</c> already builds the version from its predecessor.
/// </summary>
public partial class ConstrainBillingDocumentSupersession : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.billing_document_versions
                ADD COLUMN supersedes_version_number integer GENERATED ALWAYS AS (version_number - 1) STORED;
            ALTER TABLE public.billing_document_versions
                ADD CONSTRAINT billing_document_lineage_key
                UNIQUE (account_id, version_id, order_id, document_id, kind, version_number);
            ALTER TABLE public.billing_document_versions
                ADD CONSTRAINT billing_document_predecessor_fkey
                FOREIGN KEY (account_id, supersedes_version_id, order_id, document_id, kind, supersedes_version_number)
                REFERENCES public.billing_document_versions (account_id, version_id, order_id, document_id, kind, version_number);
            DROP TRIGGER check_billing_document_supersession ON public.billing_document_versions;
            DROP FUNCTION public.guard_billing_document_supersession();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
