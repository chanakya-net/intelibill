using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddExportJobsAndTallyStorageKey : Migration
{
    private static readonly string[] CreatedAtIndexColumns = ["shop_id", "created_at", "id"];
    private static readonly bool[] CreatedAtIndexDescending = [false, true, true];
    private static readonly string[] ExpiresAtIndexColumns = ["shop_id", "expires_at"];
    private static readonly string[] StateIndexColumns = ["shop_id", "state", "created_at"];
    private static readonly string[] OperationKeyIndexColumns = ["shop_id", "operation_key"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "storage_key",
            table: "tally_export_batches",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "export_jobs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                state = table.Column<int>(type: "integer", nullable: false),
                operation_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                parameters_json = table.Column<string>(type: "jsonb", nullable: false),
                requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                storage_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                content_type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                size_bytes = table.Column<long>(type: "bigint", nullable: true),
                content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                result_metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                error_code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                error_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_export_jobs", x => x.id);
                table.CheckConstraint("ck_export_jobs_attempt_count", "attempt_count >= 0");
                table.CheckConstraint("ck_export_jobs_kind", "kind BETWEEN 1 AND 8");
                table.CheckConstraint("ck_export_jobs_size_bytes", "size_bytes IS NULL OR size_bytes >= 0");
                table.CheckConstraint("ck_export_jobs_state", "state BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "fk_export_jobs_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_export_jobs_users_requested_by",
                    column: x => x.requested_by,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_export_jobs_requested_by",
            table: "export_jobs",
            column: "requested_by");

        migrationBuilder.CreateIndex(
            name: "ix_export_jobs_shop_id_created_at_id",
            table: "export_jobs",
            columns: CreatedAtIndexColumns,
            descending: CreatedAtIndexDescending);

        migrationBuilder.CreateIndex(
            name: "ix_export_jobs_shop_id_expires_at",
            table: "export_jobs",
            columns: ExpiresAtIndexColumns,
            filter: "state = 3 AND expires_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_export_jobs_shop_id_state_created_at",
            table: "export_jobs",
            columns: StateIndexColumns,
            filter: "state IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "ux_export_jobs_shop_id_operation_key",
            table: "export_jobs",
            columns: OperationKeyIndexColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            ALTER TABLE public.export_jobs ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.export_jobs FORCE ROW LEVEL SECURITY;
            CREATE POLICY export_jobs_shop_isolation ON public.export_jobs
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "export_jobs");

        migrationBuilder.DropColumn(
            name: "storage_key",
            table: "tally_export_batches");
    }
}
