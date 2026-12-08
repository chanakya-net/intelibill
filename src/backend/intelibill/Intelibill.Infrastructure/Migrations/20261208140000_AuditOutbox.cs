using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AuditOutbox : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "audit_outbox",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                payload = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit_outbox", x => new { x.shop_id, x.id });
                table.CheckConstraint("ck_audit_outbox_payload_bytes", "octet_length(payload) <= 16384");
            });

        migrationBuilder.Sql("""
            ALTER TABLE public.audit_outbox ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.audit_outbox FORCE ROW LEVEL SECURITY;

            DO $owner$ BEGIN
                EXECUTE format(
                    $policy$CREATE POLICY audit_outbox_shop_isolation ON public.audit_outbox
                        USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid OR CURRENT_USER = %L::name)
                        WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)$policy$,
                    current_user);
            END $owner$;

            ALTER TABLE public.audit_outbox SET (
                autovacuum_vacuum_scale_factor = 0,
                autovacuum_vacuum_threshold = 5000
            );

            CREATE FUNCTION public.audit_outbox_pending_shops(p_after uuid)
                RETURNS TABLE(shop_id uuid, oldest_occurred_at timestamptz)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path TO 'pg_catalog'
                AS $$
                SELECT a.shop_id, min(a.occurred_at) AS oldest_occurred_at
                FROM public.audit_outbox a
                WHERE a.shop_id > p_after
                    AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
                    AND nullif(current_setting('app.current_user_id', true), '') IS NULL
                GROUP BY a.shop_id
                ORDER BY a.shop_id
                LIMIT 100
            $$;

            REVOKE ALL ON FUNCTION public.audit_outbox_pending_shops(uuid) FROM PUBLIC;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS public.audit_outbox_pending_shops(uuid);
            """);

        migrationBuilder.DropTable(
            name: "audit_outbox");
    }
}
