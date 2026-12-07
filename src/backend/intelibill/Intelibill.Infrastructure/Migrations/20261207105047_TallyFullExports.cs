using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class TallyFullExports : Migration
{
    private static readonly string[] BatchPrincipalColumns = ["shop_id", "id"];
    private static readonly string[] BatchCompanyColumns = ["shop_id", "company_key", "requested_at"];
    private static readonly string[] BatchHistoryColumns = ["shop_id", "requested_at", "id"];
    private static readonly string[] ItemBatchColumns = ["shop_id", "batch_id"];
    private static readonly string[] ItemIdentityColumns = ["shop_id", "record_kind", "remote_id", "batch_id"];
    private static readonly string[] PartyBatchColumns = ["shop_id", "first_exported_batch_id"];
    private static readonly string[] PartyNameColumns = ["shop_id", "ledger_name_key"];
    private static readonly bool[] BatchHistoryDescending = [false, true, true];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "default_godown_name",
            table: "shop_tally_settings",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "Main Location");

        migrationBuilder.AddColumn<long>(
            name: "export_revision",
            table: "shop_tally_settings",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "invoice_mode",
            table: "shop_tally_settings",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "AccountsOnly");

        migrationBuilder.AddColumn<string>(
            name: "sales_ledger_mode",
            table: "shop_tally_settings",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Single");

        migrationBuilder.AddColumn<string>(
            name: "voucher_types_json",
            table: "shop_tally_settings",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'{}'::jsonb");

        migrationBuilder.AddColumn<string>(
            name: "walk_in_handling",
            table: "shop_tally_settings",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "CashLedger");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "voided_at",
            table: "credit_notes",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "tally_export_batches",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                company_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                from = table.Column<DateOnly>(type: "date", nullable: false),
                to = table.Column<DateOnly>(type: "date", nullable: false),
                requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                master_count = table.Column<int>(type: "integer", nullable: false),
                voucher_count = table.Column<int>(type: "integer", nullable: false),
                alter_count = table.Column<int>(type: "integer", nullable: false),
                cancel_count = table.Column<int>(type: "integer", nullable: false),
                file_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                content = table.Column<byte[]>(type: "bytea", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tally_export_batches", x => x.id);
                table.UniqueConstraint("ak_tally_export_batches_shop_id_id", x => new { x.shop_id, x.id });
                table.CheckConstraint("ck_tally_export_batches_mode", "mode IN ('OnlyNew', 'Full')");
                table.CheckConstraint("ck_tally_export_batches_scope", "scope IN ('Masters', 'Vouchers', 'All', 'OpeningBalances')");
                table.ForeignKey(
                    name: "fk_tally_export_batches_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "tally_ledger_mappings",
            columns: table => new
            {
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                qualifier = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ledger_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                parent_group = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tally_ledger_mappings", x => new { x.shop_id, x.role, x.qualifier });
                table.ForeignKey(
                    name: "fk_tally_ledger_mappings_shop_tally_settings_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shop_tally_settings",
                    principalColumn: "shop_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "tally_export_items",
            columns: table => new
            {
                batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                record_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                remote_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                action = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                voucher_number = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                voucher_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                is_stock_only = table.Column<bool>(type: "boolean", nullable: false),
                voucher_date = table.Column<DateOnly>(type: "date", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tally_export_items", x => new { x.batch_id, x.record_kind, x.remote_id });
                table.CheckConstraint("ck_tally_export_items_action", "action IN ('Create', 'Alter', 'Cancel')");
                table.CheckConstraint("ck_tally_export_items_kind", "record_kind IN ('Master', 'Voucher')");
                table.ForeignKey(
                    name: "fk_tally_export_items_tally_export_batches_shop_id_batch_id",
                    columns: x => new { x.shop_id, x.batch_id },
                    principalTable: "tally_export_batches",
                    principalColumns: BatchPrincipalColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "tally_party_ledgers",
            columns: table => new
            {
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                party_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                party_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ledger_name_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                first_exported_batch_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tally_party_ledgers", x => new { x.shop_id, x.party_kind, x.party_id });
                table.CheckConstraint("ck_tally_party_ledgers_kind", "party_kind IN ('Customer', 'Supplier')");
                table.ForeignKey(
                    name: "fk_tally_party_ledgers_tally_export_batches_shop_id_first_expo",
                    columns: x => new { x.shop_id, x.first_exported_batch_id },
                    principalTable: "tally_export_batches",
                    principalColumns: BatchPrincipalColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_tally_export_batches_shop_id_company_key_requested_at",
            table: "tally_export_batches",
            columns: BatchCompanyColumns);

        migrationBuilder.CreateIndex(
            name: "ix_tally_export_batches_shop_id_requested_at_id",
            table: "tally_export_batches",
            columns: BatchHistoryColumns,
            descending: BatchHistoryDescending);

        migrationBuilder.CreateIndex(
            name: "ix_tally_export_items_shop_id_batch_id",
            table: "tally_export_items",
            columns: ItemBatchColumns);

        migrationBuilder.CreateIndex(
            name: "ix_tally_export_items_shop_id_record_kind_remote_id_batch_id",
            table: "tally_export_items",
            columns: ItemIdentityColumns);

        migrationBuilder.CreateIndex(
            name: "ix_tally_party_ledgers_shop_id_first_exported_batch_id",
            table: "tally_party_ledgers",
            columns: PartyBatchColumns);

        migrationBuilder.CreateIndex(
            name: "ix_tally_party_ledgers_shop_id_ledger_name_key",
            table: "tally_party_ledgers",
            columns: PartyNameColumns,
            unique: true);

        migrationBuilder.Sql("""
            ALTER TABLE public.tally_export_batches ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.tally_export_batches FORCE ROW LEVEL SECURITY;
            CREATE POLICY tally_export_batches_shop_isolation ON public.tally_export_batches
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.tally_export_items ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.tally_export_items FORCE ROW LEVEL SECURITY;
            CREATE POLICY tally_export_items_shop_isolation ON public.tally_export_items
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.tally_ledger_mappings ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.tally_ledger_mappings FORCE ROW LEVEL SECURITY;
            CREATE POLICY tally_ledger_mappings_shop_isolation ON public.tally_ledger_mappings
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.tally_party_ledgers ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.tally_party_ledgers FORCE ROW LEVEL SECURITY;
            CREATE POLICY tally_party_ledgers_shop_isolation ON public.tally_party_ledgers
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            CREATE TRIGGER tally_export_items_immutable BEFORE UPDATE OR DELETE ON public.tally_export_items
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER tally_export_items_reject_truncate BEFORE TRUNCATE ON public.tally_export_items
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER tally_party_ledgers_immutable BEFORE UPDATE OR DELETE ON public.tally_party_ledgers
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER tally_party_ledgers_reject_truncate BEFORE TRUNCATE ON public.tally_party_ledgers
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "tally_export_items");

        migrationBuilder.DropTable(
            name: "tally_ledger_mappings");

        migrationBuilder.DropTable(
            name: "tally_party_ledgers");

        migrationBuilder.DropTable(
            name: "tally_export_batches");

        migrationBuilder.DropColumn(
            name: "default_godown_name",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "export_revision",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "invoice_mode",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "sales_ledger_mode",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "voucher_types_json",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "walk_in_handling",
            table: "shop_tally_settings");

        migrationBuilder.DropColumn(
            name: "voided_at",
            table: "credit_notes");
    }
}
