using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class GstOutwardLedger : Migration
{
    private static readonly string[] ShopGstinDocNumberColumns = ["shop_id", "gstin", "doc_number"];
    private static readonly string[] ShopReturnPeriodColumns = ["shop_id", "return_period"];
    private static readonly string[] SaleLineColumns = ["sale_id", "line_number"];
    private static readonly string[] SaleReturnLineColumns = ["sale_return_id", "entry_kind", "line_number"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "gst_outward_lines",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                seller_tax_regime = table.Column<int>(type: "integer", nullable: false),
                doc_kind = table.Column<int>(type: "integer", nullable: false),
                entry_kind = table.Column<int>(type: "integer", nullable: false),
                reverses_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                doc_type = table.Column<int>(type: "integer", nullable: false),
                doc_series = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                doc_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                doc_date = table.Column<DateOnly>(type: "date", nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                fiscal_year_start = table.Column<int>(type: "integer", nullable: false),
                sale_id = table.Column<Guid>(type: "uuid", nullable: true),
                sale_return_id = table.Column<Guid>(type: "uuid", nullable: true),
                original_doc_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                original_doc_date = table.Column<DateOnly>(type: "date", nullable: true),
                buyer_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                buyer_state_code = table.Column<string>(type: "char(2)", maxLength: 2, nullable: true),
                buyer_reg_type = table.Column<int>(type: "integer", nullable: false),
                place_of_supply = table.Column<string>(type: "char(2)", maxLength: 2, nullable: false),
                is_interstate = table.Column<bool>(type: "boolean", nullable: false),
                reverse_charge = table.Column<bool>(type: "boolean", nullable: false),
                line_number = table.Column<int>(type: "integer", nullable: false),
                supply_class = table.Column<int>(type: "integer", nullable: false),
                needs_class_review = table.Column<bool>(type: "boolean", nullable: false),
                hsn_sac = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                uqc = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                taxable_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                sgst_utgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cess = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                is_union_territory_tax = table.Column<bool>(type: "boolean", nullable: false),
                invoice_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                snapshot_version = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_outward_lines", x => x.id);
                table.CheckConstraint("ck_gst_outward_lines_cancellation_ref", "(entry_kind = 2) = (reverses_line_id IS NOT NULL)");
                table.CheckConstraint("ck_gst_outward_lines_doc_kind", "doc_kind IN (1, 2)");
                table.CheckConstraint("ck_gst_outward_lines_entry_kind", "entry_kind IN (1, 2)");
                table.CheckConstraint("ck_gst_outward_lines_enums_and_ranges", "supply_class BETWEEN 1 AND 4 AND buyer_reg_type BETWEEN 0 AND 4 AND seller_tax_regime IN (1, 2) AND return_period % 100 BETWEEN 1 AND 12 AND return_period >= 201707 AND line_number > 0 AND rate_percent >= 0");
                table.CheckConstraint("ck_gst_outward_lines_sign", "(((doc_kind = 2) <> (entry_kind = 2)) AND taxable_value <= 0 AND igst <= 0 AND cgst <= 0 AND sgst_utgst <= 0 AND cess <= 0 AND quantity <= 0 AND invoice_value <= 0) OR (((doc_kind = 2) = (entry_kind = 2)) AND taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0 AND quantity >= 0 AND invoice_value >= 0)");
                table.CheckConstraint("ck_gst_outward_lines_source", "num_nonnulls(sale_id, sale_return_id) = 1 AND (doc_kind = 1) = (sale_id IS NOT NULL) AND (doc_kind <> 2 OR (original_doc_number IS NOT NULL AND original_doc_date IS NOT NULL))");
                table.CheckConstraint("ck_gst_outward_lines_supply_class_tax", "supply_class = 1 OR (igst = 0 AND cgst = 0 AND sgst_utgst = 0 AND cess = 0)");
                table.CheckConstraint("ck_gst_outward_lines_tax_head", "(NOT is_interstate OR (cgst = 0 AND sgst_utgst = 0)) AND (is_interstate OR igst = 0)");
                table.ForeignKey(
                    name: "fk_gst_outward_lines_gst_outward_lines_reverses_line_id",
                    column: x => x.reverses_line_id,
                    principalTable: "gst_outward_lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_outward_lines_sale_returns_sale_return_id",
                    column: x => x.sale_return_id,
                    principalTable: "sale_returns",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_outward_lines_sales_sale_id",
                    column: x => x.sale_id,
                    principalTable: "sales",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_outward_lines_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_gst_outward_lines_shop_id_gstin_doc_number",
            table: "gst_outward_lines",
            columns: ShopGstinDocNumberColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_outward_lines_shop_id_return_period",
            table: "gst_outward_lines",
            columns: ShopReturnPeriodColumns);

        migrationBuilder.CreateIndex(
            name: "ux_gst_outward_lines_reverses_line_id",
            table: "gst_outward_lines",
            column: "reverses_line_id",
            unique: true,
            filter: "reverses_line_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_gst_outward_lines_sale_line",
            table: "gst_outward_lines",
            columns: SaleLineColumns,
            unique: true,
            filter: "sale_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_gst_outward_lines_sale_return_line",
            table: "gst_outward_lines",
            columns: SaleReturnLineColumns,
            unique: true,
            filter: "sale_return_id IS NOT NULL");

        migrationBuilder.Sql("""
            ALTER TABLE public.gst_outward_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_outward_lines FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_outward_lines_shop_isolation ON public.gst_outward_lines
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            CREATE FUNCTION public.gst_ledger_reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'GST ledger lines are immutable' USING ERRCODE = '23514';
            END;
            $$;
            CREATE TRIGGER gst_outward_lines_immutable BEFORE UPDATE OR DELETE ON public.gst_outward_lines
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gst_outward_lines_no_truncate BEFORE TRUNCATE ON public.gst_outward_lines
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS gst_outward_lines_no_truncate ON public.gst_outward_lines;
            DROP TRIGGER IF EXISTS gst_outward_lines_immutable ON public.gst_outward_lines;
            DROP POLICY IF EXISTS gst_outward_lines_shop_isolation ON public.gst_outward_lines;
            """);

        migrationBuilder.DropTable(
            name: "gst_outward_lines");

        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS public.gst_ledger_reject_mutation();
            """);
    }
}
