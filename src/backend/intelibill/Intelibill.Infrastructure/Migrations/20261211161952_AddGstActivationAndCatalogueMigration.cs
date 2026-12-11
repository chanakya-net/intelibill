using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddGstActivationAndCatalogueMigration : Migration
{
    private static readonly string[] ScanPrincipalColumns = ["id", "shop_id"];
    private static readonly string[] ScanShopColumns = ["scan_id", "shop_id"];
    private static readonly string[] ShopOperationKeyColumns = ["shop_id", "operation_key"];
    private static readonly string[] ShopScanCreatedAtColumns = ["shop_id", "scan_id", "created_at"];
    private static readonly string[] RowUniqueSellableColumns = ["shop_id", "scan_id", "sellable_kind", "sellable_id"];
    private static readonly string[] RowStatusOrderColumns = ["shop_id", "scan_id", "status", "display_name", "id"];
    private static readonly string[] ScanCreatedOrderColumns = ["shop_id", "created_at", "id"];
    private static readonly string[] ScanFingerprintStatusColumns = ["shop_id", "target_fingerprint", "status"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "gst_conversion_revision",
            table: "shops",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "offline_cutover_drain_started_at",
            table: "shops",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "tax_profile_activated_at",
            table: "shops",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "tax_profile_revision",
            table: "shops",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "sales_gst_approved_at",
            table: "services",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "sales_gst_approved_by_user_id",
            table: "services",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "sales_gst_approved_revision",
            table: "services",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "sales_gst_approved_at",
            table: "items",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "sales_gst_approved_by_user_id",
            table: "items",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "sales_gst_approved_revision",
            table: "items",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "gst_conversion_revision",
            table: "invoice_leases",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "tax_profile_revision",
            table: "invoice_leases",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "gst_catalogue_scans",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                target_mode = table.Column<int>(type: "integer", nullable: false),
                target_tax_profile_revision = table.Column<int>(type: "integer", nullable: true),
                target_tax_regime = table.Column<int>(type: "integer", nullable: false),
                target_gstin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                target_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                target_effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                target_min_hsn_digits = table.Column<int>(type: "integer", nullable: false),
                target_fingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                goods_cursor_id = table.Column<Guid>(type: "uuid", nullable: true),
                services_cursor_id = table.Column<Guid>(type: "uuid", nullable: true),
                goods_enumeration_complete = table.Column<bool>(type: "boolean", nullable: false),
                services_enumeration_complete = table.Column<bool>(type: "boolean", nullable: false),
                total_count = table.Column<int>(type: "integer", nullable: false),
                scanned_count = table.Column<int>(type: "integer", nullable: false),
                ready_count = table.Column<int>(type: "integer", nullable: false),
                needs_review_count = table.Column<int>(type: "integer", nullable: false),
                applied_count = table.Column<int>(type: "integer", nullable: false),
                failed_count = table.Column<int>(type: "integer", nullable: false),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_catalogue_scans", x => x.id);
                table.UniqueConstraint("ak_gst_catalogue_scans_id_shop_id", x => new { x.id, x.shop_id });
                table.CheckConstraint("ck_gst_catalogue_scans_status", "status BETWEEN 1 AND 5");
                table.CheckConstraint("ck_gst_catalogue_scans_target_mode", "target_mode BETWEEN 1 AND 2");
                table.ForeignKey(
                    name: "fk_gst_catalogue_scans_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "gst_catalogue_bulk_applies",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                operation_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                activation_revision = table.Column<int>(type: "integer", nullable: false),
                price_policy = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                total_count = table.Column<int>(type: "integer", nullable: false),
                applied_count = table.Column<int>(type: "integer", nullable: false),
                stale_count = table.Column<int>(type: "integer", nullable: false),
                failed_count = table.Column<int>(type: "integer", nullable: false),
                results_json = table.Column<string>(type: "jsonb", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_catalogue_bulk_applies", x => x.id);
                table.CheckConstraint("ck_gst_catalogue_bulk_applies_policy", "price_policy BETWEEN 1 AND 2");
                table.CheckConstraint("ck_gst_catalogue_bulk_applies_status", "status BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "fk_gst_catalogue_bulk_applies_gst_catalogue_scans_scan_id_shop",
                    columns: x => new { x.scan_id, x.shop_id },
                    principalTable: "gst_catalogue_scans",
                    principalColumns: ScanPrincipalColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "gst_catalogue_scan_rows",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                sellable_kind = table.Column<int>(type: "integer", nullable: false),
                sellable_id = table.Column<Guid>(type: "uuid", nullable: false),
                display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                variant_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                barcode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                uom = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                input_version = table.Column<long>(type: "bigint", nullable: false),
                lots_version_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                current_selling_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                current_hsn_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                current_supply_class = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                current_tax_rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                current_tax_included = table.Column<bool>(type: "boolean", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                proposed_hsn_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                proposed_supply_class = table.Column<int>(type: "integer", nullable: true),
                proposed_tax_rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                evidence_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                evidence_summary = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                evidence_json = table.Column<string>(type: "jsonb", nullable: true),
                review_reason_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                group_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                row_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_catalogue_scan_rows", x => x.id);
                table.CheckConstraint("ck_gst_catalogue_scan_rows_current_supply_class", "current_supply_class BETWEEN 1 AND 4");
                table.CheckConstraint("ck_gst_catalogue_scan_rows_kind", "sellable_kind BETWEEN 1 AND 2");
                table.CheckConstraint("ck_gst_catalogue_scan_rows_proposed_supply_class", "proposed_supply_class IS NULL OR proposed_supply_class BETWEEN 1 AND 4");
                table.CheckConstraint("ck_gst_catalogue_scan_rows_status", "status BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "fk_gst_catalogue_scan_rows_gst_catalogue_scans_scan_id_shop_id",
                    columns: x => new { x.scan_id, x.shop_id },
                    principalTable: "gst_catalogue_scans",
                    principalColumns: ScanPrincipalColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_shops_gst_conversion_revision",
            table: "shops",
            sql: "gst_conversion_revision IS NULL OR gst_conversion_revision >= 1");

        migrationBuilder.AddCheckConstraint(
            name: "ck_shops_tax_profile_revision",
            table: "shops",
            sql: "tax_profile_revision >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_services_sales_gst_approved_revision",
            table: "services",
            sql: "sales_gst_approved_revision IS NULL OR sales_gst_approved_revision >= 1");

        migrationBuilder.AddCheckConstraint(
            name: "ck_items_sales_gst_approved_revision",
            table: "items",
            sql: "sales_gst_approved_revision IS NULL OR sales_gst_approved_revision >= 1");

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_bulk_applies_scan_id_shop_id",
            table: "gst_catalogue_bulk_applies",
            columns: ScanShopColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_bulk_applies_shop_id_operation_key",
            table: "gst_catalogue_bulk_applies",
            columns: ShopOperationKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_bulk_applies_shop_id_scan_id_created_at",
            table: "gst_catalogue_bulk_applies",
            columns: ShopScanCreatedAtColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_scan_rows_scan_id_shop_id",
            table: "gst_catalogue_scan_rows",
            columns: ScanShopColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_scan_rows_shop_id_scan_id_sellable_kind_sella",
            table: "gst_catalogue_scan_rows",
            columns: RowUniqueSellableColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_scan_rows_shop_id_scan_id_status_display_name",
            table: "gst_catalogue_scan_rows",
            columns: RowStatusOrderColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_scans_shop_id_created_at_id",
            table: "gst_catalogue_scans",
            columns: ScanCreatedOrderColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_catalogue_scans_shop_id_target_fingerprint_status",
            table: "gst_catalogue_scans",
            columns: ScanFingerprintStatusColumns);

        migrationBuilder.Sql("""
            ALTER TABLE public.gst_catalogue_scans ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_catalogue_scans FORCE ROW LEVEL SECURITY;
            DO $owner$ BEGIN
                EXECUTE format(
                    $policy$CREATE POLICY gst_catalogue_scans_shop_isolation ON public.gst_catalogue_scans
                        USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid OR CURRENT_USER = %L::name)
                        WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)$policy$,
                    current_user);
            END $owner$;

            ALTER TABLE public.gst_catalogue_scan_rows ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_catalogue_scan_rows FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_catalogue_scan_rows_shop_isolation ON public.gst_catalogue_scan_rows
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            ALTER TABLE public.gst_catalogue_bulk_applies ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_catalogue_bulk_applies FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_catalogue_bulk_applies_shop_isolation ON public.gst_catalogue_bulk_applies
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            CREATE FUNCTION public.claimable_gst_catalogue_scan_shops(p_now timestamptz, p_after uuid)
                RETURNS TABLE(shop_id uuid)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path TO 'pg_catalog'
                AS $$
                SELECT DISTINCT s.shop_id
                FROM public.gst_catalogue_scans s
                WHERE (s.status = 1 OR (s.status = 2 AND s.lease_expires_at <= p_now))
                    AND s.shop_id > p_after
                    AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
                    AND nullif(current_setting('app.current_user_id', true), '') IS NULL
                ORDER BY s.shop_id
                LIMIT 100
            $$;

            REVOKE ALL ON FUNCTION public.claimable_gst_catalogue_scan_shops(timestamptz, uuid) FROM PUBLIC;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS public.claimable_gst_catalogue_scan_shops(timestamptz, uuid);
            """);

        migrationBuilder.DropTable(
            name: "gst_catalogue_bulk_applies");

        migrationBuilder.DropTable(
            name: "gst_catalogue_scan_rows");

        migrationBuilder.DropTable(
            name: "gst_catalogue_scans");

        migrationBuilder.DropCheckConstraint(
            name: "ck_shops_gst_conversion_revision",
            table: "shops");

        migrationBuilder.DropCheckConstraint(
            name: "ck_shops_tax_profile_revision",
            table: "shops");

        migrationBuilder.DropCheckConstraint(
            name: "ck_services_sales_gst_approved_revision",
            table: "services");

        migrationBuilder.DropCheckConstraint(
            name: "ck_items_sales_gst_approved_revision",
            table: "items");

        migrationBuilder.DropColumn(
            name: "gst_conversion_revision",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "offline_cutover_drain_started_at",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "tax_profile_activated_at",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "tax_profile_revision",
            table: "shops");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_at",
            table: "services");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_by_user_id",
            table: "services");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_revision",
            table: "services");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_at",
            table: "items");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_by_user_id",
            table: "items");

        migrationBuilder.DropColumn(
            name: "sales_gst_approved_revision",
            table: "items");

        migrationBuilder.DropColumn(
            name: "gst_conversion_revision",
            table: "invoice_leases");

        migrationBuilder.DropColumn(
            name: "tax_profile_revision",
            table: "invoice_leases");
    }
}
