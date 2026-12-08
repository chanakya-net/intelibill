using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class IdentityAuditOutbox : Migration
{
    private static readonly string[] UserIdIdColumns = ["user_id", "id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "identity_audit_outbox",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                payload = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_identity_audit_outbox", x => x.id);
                table.CheckConstraint("ck_identity_audit_outbox_payload_bytes", "octet_length(payload) <= 16384");
            });

        migrationBuilder.CreateIndex(
            name: "ix_identity_audit_outbox_user_id_id",
            table: "identity_audit_outbox",
            columns: UserIdIdColumns);

        migrationBuilder.Sql("""
            ALTER TABLE public.identity_audit_outbox SET (
                autovacuum_vacuum_scale_factor = 0,
                autovacuum_vacuum_threshold = 5000
            );
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "identity_audit_outbox");
    }
}
