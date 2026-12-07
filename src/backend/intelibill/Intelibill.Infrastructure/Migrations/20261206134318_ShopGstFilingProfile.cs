using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddShopGstFilingProfile : Migration
{
    private static readonly string[] MembershipPrincipalColumns = ["shop_id", "user_id"];
    private static readonly string[] DeclaredByIndexColumns = ["shop_id", "declared_by_user_id"];
    private static readonly string[] EffectiveFromIndexColumns = ["shop_id", "effective_from"];
    private static readonly string[] RevisionIndexColumns = ["shop_id", "revision"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "gst_registration_date",
            table: "shops",
            type: "date",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "shop_gst_filing_profile_revisions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false),
                effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                filing_frequency = table.Column<int>(type: "integer", nullable: false),
                turnover_band = table.Column<int>(type: "integer", nullable: false),
                declared_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                declared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_shop_gst_filing_profile_revisions", x => x.id);
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_band",
                    "turnover_band IN (1, 2)");
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_effective_from_month_start",
                    "extract(day from effective_from) = 1");
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_frequency",
                    "filing_frequency IN (1, 2)");
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_quarterly_band",
                    "filing_frequency <> 2 OR turnover_band = 1");
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_reason",
                    "length(btrim(reason)) BETWEEN 1 AND 500");
                table.CheckConstraint(
                    "ck_shop_gst_filing_profile_revisions_revision",
                    "revision > 0");
                table.ForeignKey(
                    name: "fk_shop_gst_filing_profile_revisions_shop_memberships_shop_id_",
                    columns: x => new { x.shop_id, x.declared_by_user_id },
                    principalTable: "shop_memberships",
                    principalColumns: MembershipPrincipalColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_shop_gst_filing_profile_revisions_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_shops_gst_registration_date",
            table: "shops",
            sql: "gst_registration_date IS NULL OR gst_registration_date >= DATE '2017-07-01'");

        migrationBuilder.CreateIndex(
            name: "ix_shop_gst_filing_profile_revisions_shop_id_declared_by_user_",
            table: "shop_gst_filing_profile_revisions",
            columns: DeclaredByIndexColumns);

        migrationBuilder.CreateIndex(
            name: "ix_shop_gst_filing_profile_revisions_shop_id_effective_from",
            table: "shop_gst_filing_profile_revisions",
            columns: EffectiveFromIndexColumns);

        migrationBuilder.CreateIndex(
            name: "ix_shop_gst_filing_profile_revisions_shop_id_revision",
            table: "shop_gst_filing_profile_revisions",
            columns: RevisionIndexColumns,
            unique: true);

        migrationBuilder.Sql("""
            ALTER TABLE public.shop_gst_filing_profile_revisions ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_gst_filing_profile_revisions FORCE ROW LEVEL SECURITY;
            CREATE POLICY shop_gst_filing_profile_revisions_shop_isolation ON public.shop_gst_filing_profile_revisions
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            CREATE TRIGGER shop_gst_filing_profile_revisions_immutable BEFORE UPDATE OR DELETE
                ON public.shop_gst_filing_profile_revisions FOR EACH ROW EXECUTE FUNCTION public.till_reject_fact_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS shop_gst_filing_profile_revisions_immutable ON public.shop_gst_filing_profile_revisions;
            DROP POLICY IF EXISTS shop_gst_filing_profile_revisions_shop_isolation ON public.shop_gst_filing_profile_revisions;
            """);

        migrationBuilder.DropTable(
            name: "shop_gst_filing_profile_revisions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_shops_gst_registration_date",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "gst_registration_date",
            table: "shops");
    }
}
