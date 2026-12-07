using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class Gstr3bAdjustments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "prepared_figures_json",
            table: "gst_return_periods",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_gst_return_periods_shop_id_id",
            table: "gst_return_periods",
            columns: ["shop_id", "id"]);

        migrationBuilder.CreateTable(
            name: "gstr3b_adjustments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                return_period_id = table.Column<Guid>(type: "uuid", nullable: false),
                row = table.Column<int>(type: "integer", nullable: false),
                basis = table.Column<int>(type: "integer", nullable: false),
                taxable_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cess = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                rcm_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                offset_reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                reverses_adjustment_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gstr3b_adjustments", x => x.id);
                table.UniqueConstraint(
                    "ak_gstr3b_adjustments_shop_id_return_period_id_id", x => new { x.shop_id, x.return_period_id, x.id });
                table.CheckConstraint(
                    "ck_gstr3b_adjustment_amounts",
                    "coalesce(taxable_value, 0) >= 0 AND igst >= 0 AND cgst >= 0 AND cess >= 0 AND sgst >= 0 "
                    + "AND igst + cgst + sgst + cess > 0");
                table.CheckConstraint("ck_gstr3b_adjustment_reason", "length(btrim(reason)) > 0");
                table.ForeignKey(
                    name: "fk_gstr3b_adjustments_gst_return_periods_shop_id_return_period",
                    columns: x => new { x.shop_id, x.return_period_id },
                    principalTable: "gst_return_periods",
                    principalColumns: ["shop_id", "id"],
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gstr3b_adjustments_gstr3b_adjustments_shop_id_return_period",
                    columns: x => new { x.shop_id, x.return_period_id, x.reverses_adjustment_id },
                    principalTable: "gstr3b_adjustments",
                    principalColumns: ["shop_id", "return_period_id", "id"],
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_gstr3b_adjustments_reverses_adjustment_id",
            table: "gstr3b_adjustments",
            column: "reverses_adjustment_id",
            unique: true,
            filter: "reverses_adjustment_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_gstr3b_adjustments_shop_id_return_period_id_created_at",
            table: "gstr3b_adjustments",
            columns: ["shop_id", "return_period_id", "created_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_gstr3b_adjustments_shop_id_return_period_id_reverses_adjust",
            table: "gstr3b_adjustments",
            columns: ["shop_id", "return_period_id", "reverses_adjustment_id"]);

        migrationBuilder.CreateIndex(
            name: "ix_gstr3b_adjustments_shop_id_rcm_document_id",
            table: "gstr3b_adjustments",
            columns: ["shop_id", "rcm_document_id"],
            filter: "rcm_document_id IS NOT NULL");

        migrationBuilder.Sql("""
            ALTER TABLE public.gstr3b_adjustments ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gstr3b_adjustments FORCE ROW LEVEL SECURITY;
            CREATE POLICY gstr3b_adjustments_shop_isolation ON public.gstr3b_adjustments
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            CREATE TRIGGER gstr3b_adjustments_immutable BEFORE UPDATE OR DELETE ON public.gstr3b_adjustments
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gstr3b_adjustments_no_truncate BEFORE TRUNCATE ON public.gstr3b_adjustments
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "gstr3b_adjustments");

        migrationBuilder.DropColumn(
            name: "prepared_figures_json",
            table: "gst_return_periods");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_gst_return_periods_shop_id_id",
            table: "gst_return_periods");
    }
}
