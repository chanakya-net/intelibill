using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class Gstr2bReconciliation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "gstr2b_imports",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                import_version = table.Column<int>(type: "integer", nullable: false),
                is_current = table.Column<bool>(type: "boolean", nullable: false),
                source_format = table.Column<int>(type: "integer", nullable: false),
                schema_version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                generated_on = table.Column<DateOnly>(type: "date", nullable: true),
                content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                raw_document = table.Column<string>(type: "text", nullable: false),
                document_count = table.Column<int>(type: "integer", nullable: false),
                total_taxable = table.Column<decimal>(type: "numeric(24,2)", precision: 24, scale: 2, nullable: false),
                total_igst = table.Column<decimal>(type: "numeric(24,2)", precision: 24, scale: 2, nullable: false),
                total_cgst = table.Column<decimal>(type: "numeric(24,2)", precision: 24, scale: 2, nullable: false),
                total_sgst = table.Column<decimal>(type: "numeric(24,2)", precision: 24, scale: 2, nullable: false),
                total_cess = table.Column<decimal>(type: "numeric(24,2)", precision: 24, scale: 2, nullable: false),
                imported_by = table.Column<Guid>(type: "uuid", nullable: false),
                imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_matched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr2b_imports", x => x.id);
                table.UniqueConstraint("ak_gstr2b_import_scope", x => new { x.id, x.shop_id, x.recipient_gstin, x.return_period });
                table.CheckConstraint("ck_gstr2b_import_current", "is_current = (superseded_at IS NULL)");
                table.CheckConstraint("ck_gstr2b_import_format", "source_format IN (1, 2)");
                table.CheckConstraint("ck_gstr2b_import_hash", "content_sha256 ~ '^[0-9a-fA-F]{64}$'");
                table.CheckConstraint("ck_gstr2b_import_month", "return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
                table.CheckConstraint("ck_gstr2b_import_version", "import_version > 0 AND document_count BETWEEN 0 AND 20000");
                table.ForeignKey(
                    name: "fk_gstr2b_imports_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gstr2b_lines",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                import_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                section = table.Column<int>(type: "integer", nullable: false),
                document_kind = table.Column<int>(type: "integer", nullable: false),
                supplier_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                supplier_trade_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                supplier_filing_period = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                supplier_filed_on = table.Column<DateOnly>(type: "date", nullable: true),
                document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                document_date = table.Column<DateOnly>(type: "date", nullable: false),
                match_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                original_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                original_document_date = table.Column<DateOnly>(type: "date", nullable: true),
                document_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                reverse_charge = table.Column<bool>(type: "boolean", nullable: false),
                itc_availability = table.Column<int>(type: "integer", nullable: false),
                itc_unavailable_reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                taxable_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cess = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                source_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                irn = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr2b_lines", x => x.id);
                table.UniqueConstraint("ak_gstr2b_line_import", x => new { x.id, x.import_id });
                table.UniqueConstraint("ak_gstr2b_line_scope", x => new { x.id, x.shop_id, x.recipient_gstin, x.return_period });
                table.CheckConstraint("ck_gstr2b_line_amounts", "document_value >= 0 AND taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst >= 0 AND cess >= 0");
                table.CheckConstraint("ck_gstr2b_line_enums", "section BETWEEN 1 AND 8 AND document_kind BETWEEN 1 AND 5 AND itc_availability BETWEEN 1 AND 6");
                table.CheckConstraint("ck_gstr2b_line_trade", "(section <= 4) = (match_key IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_gstr2b_line_import",
                    columns: x => new { x.import_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_imports",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gstr2b_match_cases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                match_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                opened_outcome = table.Column<int>(type: "integer", nullable: false),
                current_outcome = table.Column<int>(type: "integer", nullable: false),
                gstr2b_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                is_current = table.Column<bool>(type: "boolean", nullable: false),
                evidence_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                status = table.Column<int>(type: "integer", nullable: false),
                resolution = table.Column<int>(type: "integer", nullable: true),
                resolution_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                linked_supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                linked_gstr2b_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                linked_evidence_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ineligibility_reason = table.Column<int>(type: "integer", nullable: true),
                deferred_to_period = table.Column<int>(type: "integer", nullable: true),
                supplier_flagged = table.Column<bool>(type: "boolean", nullable: false),
                opened_by = table.Column<Guid>(type: "uuid", nullable: false),
                resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr2b_match_cases", x => x.id);
                table.UniqueConstraint("ak_gstr2b_case_scope", x => new { x.id, x.shop_id, x.recipient_gstin, x.return_period });
                table.CheckConstraint("ck_gstr2b_case_deferred", "COALESCE(resolution = 4, FALSE) = (deferred_to_period IS NOT NULL) AND (deferred_to_period IS NULL OR deferred_to_period > return_period)");
                table.CheckConstraint("ck_gstr2b_case_ineligible", "COALESCE(resolution = 3, FALSE) = (ineligibility_reason IS NOT NULL) AND (ineligibility_reason IS NULL OR ineligibility_reason IN (1, 2, 3, 4, 9))");
                table.CheckConstraint("ck_gstr2b_case_link", "(COALESCE(resolution IN (1, 2), FALSE) AND num_nonnulls(linked_gstr2b_line_id, linked_supplier_bill_id, linked_evidence_hash) = 3) OR (COALESCE(resolution NOT IN (1, 2), TRUE) AND num_nonnulls(linked_gstr2b_line_id, linked_supplier_bill_id, linked_evidence_hash) = 0)");
                table.CheckConstraint("ck_gstr2b_case_month", "return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
                table.CheckConstraint("ck_gstr2b_case_outcome", "opened_outcome BETWEEN 2 AND 6 AND current_outcome BETWEEN 1 AND 6");
                table.CheckConstraint("ck_gstr2b_case_resolution", "(status = 1 AND num_nonnulls(resolution, resolved_at, resolved_by) = 0) OR (status = 2 AND resolution IN (1, 2, 3, 4, 6) AND num_nonnulls(resolution, resolved_at, resolved_by) = 3)");
                table.ForeignKey(
                    name: "fk_gstr2b_case_bill",
                    columns: x => new { x.supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_case_line",
                    columns: x => new { x.gstr2b_line_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_lines",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_case_linked_bill",
                    columns: x => new { x.linked_supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_case_linked_line",
                    columns: x => new { x.linked_gstr2b_line_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_lines",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_match_cases_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gstr2b_matches",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                import_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                match_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                outcome = table.Column<int>(type: "integer", nullable: false),
                gstr2b_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                differences = table.Column<int>(type: "integer", nullable: false),
                taxable_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                igst_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cgst_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                sgst_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cess_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                is_user_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr2b_matches", x => x.id);
                table.CheckConstraint("ck_gstr2b_match_confirmed", "NOT is_user_confirmed OR (gstr2b_line_id IS NOT NULL AND supplier_bill_id IS NOT NULL)");
                table.CheckConstraint("ck_gstr2b_match_outcome", "outcome BETWEEN 1 AND 6 AND differences BETWEEN 0 AND 511");
                table.CheckConstraint("ck_gstr2b_match_subject", "num_nonnulls(gstr2b_line_id, supplier_bill_id) > 0");
                table.ForeignKey(
                    name: "fk_gstr2b_match_bill",
                    columns: x => new { x.supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_match_import",
                    columns: x => new { x.import_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_imports",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_match_line",
                    columns: x => new { x.gstr2b_line_id, x.import_id },
                    principalTable: "gstr2b_lines",
                    principalColumns: new[] { "id", "import_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gstr2b_match_case_events",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                action = table.Column<int>(type: "integer", nullable: false),
                from_status = table.Column<int>(type: "integer", nullable: false),
                to_status = table.Column<int>(type: "integer", nullable: false),
                actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                linked_supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                linked_gstr2b_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                operation_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr2b_match_case_events", x => x.id);
                table.CheckConstraint("ck_gstr2b_case_event_enums", "action BETWEEN 1 AND 7 AND from_status IN (1, 2) AND to_status IN (1, 2)");
                table.ForeignKey(
                    name: "fk_gstr2b_event_bill",
                    columns: x => new { x.linked_supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_event_case",
                    columns: x => new { x.case_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_match_cases",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr2b_event_line",
                    columns: x => new { x.linked_gstr2b_line_id, x.shop_id, x.recipient_gstin, x.return_period },
                    principalTable: "gstr2b_lines",
                    principalColumns: new[] { "id", "shop_id", "recipient_gstin", "return_period" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_gstr2b_import_current",
            table: "gstr2b_imports",
            columns: new[] { "shop_id", "recipient_gstin", "return_period" },
            unique: true,
            filter: "is_current");

        migrationBuilder.CreateIndex(
            name: "ux_gstr2b_import_version",
            table: "gstr2b_imports",
            columns: new[] { "shop_id", "recipient_gstin", "return_period", "import_version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_lines_import_id_match_key",
            table: "gstr2b_lines",
            columns: new[] { "import_id", "match_key" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_lines_import_id_shop_id_recipient_gstin_return_period",
            table: "gstr2b_lines",
            columns: new[] { "import_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_lines_shop_id_recipient_gstin_return_period_import_id",
            table: "gstr2b_lines",
            columns: new[] { "shop_id", "recipient_gstin", "return_period", "import_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_case_events_case_id_shop_id_recipient_gstin_re",
            table: "gstr2b_match_case_events",
            columns: new[] { "case_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_case_events_linked_gstr2b_line_id_shop_id_reci",
            table: "gstr2b_match_case_events",
            columns: new[] { "linked_gstr2b_line_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_case_events_linked_supplier_bill_id_shop_id",
            table: "gstr2b_match_case_events",
            columns: new[] { "linked_supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_case_events_shop_id_case_id_occurred_at",
            table: "gstr2b_match_case_events",
            columns: new[] { "shop_id", "case_id", "occurred_at" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_cases_gstr2b_line_id_shop_id_recipient_gstin_r",
            table: "gstr2b_match_cases",
            columns: new[] { "gstr2b_line_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_cases_linked_gstr2b_line_id_shop_id_recipient_",
            table: "gstr2b_match_cases",
            columns: new[] { "linked_gstr2b_line_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_cases_linked_supplier_bill_id_shop_id",
            table: "gstr2b_match_cases",
            columns: new[] { "linked_supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_cases_shop_id_recipient_gstin_return_period_st",
            table: "gstr2b_match_cases",
            columns: new[] { "shop_id", "recipient_gstin", "return_period", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_match_cases_supplier_bill_id_shop_id",
            table: "gstr2b_match_cases",
            columns: new[] { "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ux_gstr2b_case_key",
            table: "gstr2b_match_cases",
            columns: new[] { "shop_id", "recipient_gstin", "return_period", "match_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_matches_gstr2b_line_id_import_id",
            table: "gstr2b_matches",
            columns: new[] { "gstr2b_line_id", "import_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_matches_import_id_outcome_id",
            table: "gstr2b_matches",
            columns: new[] { "import_id", "outcome", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_matches_import_id_shop_id_recipient_gstin_return_per",
            table: "gstr2b_matches",
            columns: new[] { "import_id", "shop_id", "recipient_gstin", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_matches_shop_id_recipient_gstin_return_period_import",
            table: "gstr2b_matches",
            columns: new[] { "shop_id", "recipient_gstin", "return_period", "import_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gstr2b_matches_supplier_bill_id_shop_id",
            table: "gstr2b_matches",
            columns: new[] { "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ux_gstr2b_match_bill",
            table: "gstr2b_matches",
            columns: new[] { "import_id", "supplier_bill_id" },
            unique: true,
            filter: "supplier_bill_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_gstr2b_match_line",
            table: "gstr2b_matches",
            columns: new[] { "import_id", "gstr2b_line_id" },
            unique: true,
            filter: "gstr2b_line_id IS NOT NULL");
        migrationBuilder.Sql("""
            ALTER TABLE public.gstr2b_imports ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr2b_imports FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr2b_imports_shop_isolation ON public.gstr2b_imports
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.gstr2b_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr2b_lines FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr2b_lines_shop_isolation ON public.gstr2b_lines
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.gstr2b_matches ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr2b_matches FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr2b_matches_shop_isolation ON public.gstr2b_matches
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.gstr2b_match_cases ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr2b_match_cases FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr2b_match_cases_shop_isolation ON public.gstr2b_match_cases
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.gstr2b_match_case_events ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr2b_match_case_events FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr2b_match_case_events_shop_isolation ON public.gstr2b_match_case_events
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            CREATE TRIGGER gstr2b_lines_immutable BEFORE UPDATE OR DELETE ON public.gstr2b_lines
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gstr2b_lines_no_truncate BEFORE TRUNCATE ON public.gstr2b_lines
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gstr2b_case_events_immutable BEFORE UPDATE OR DELETE ON public.gstr2b_match_case_events
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gstr2b_case_events_no_truncate BEFORE TRUNCATE ON public.gstr2b_match_case_events
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "gstr2b_match_case_events");

        migrationBuilder.DropTable(
            name: "gstr2b_matches");

        migrationBuilder.DropTable(
            name: "gstr2b_match_cases");

        migrationBuilder.DropTable(
            name: "gstr2b_lines");

        migrationBuilder.DropTable(
            name: "gstr2b_imports");
    }
}
