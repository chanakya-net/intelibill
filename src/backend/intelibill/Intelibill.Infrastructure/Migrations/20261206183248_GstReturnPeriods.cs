using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddGstReturnPeriods : Migration
{
    private static readonly string[] EventLookupColumns = ["shop_id", "gst_return_period_id", "occurred_at"];
    private static readonly string[] PeriodIdentityColumns = ["shop_id", "gstin", "return_type", "period_start"];
    private static readonly string[] PeriodStartColumns = ["shop_id", "period_start"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "gst_return_periods",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                return_type = table.Column<int>(type: "integer", nullable: false),
                period_kind = table.Column<int>(type: "integer", nullable: false),
                period_start = table.Column<DateOnly>(type: "date", nullable: false),
                period_end = table.Column<DateOnly>(type: "date", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                prepared_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                prepared_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                filed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                filed_on = table.Column<DateOnly>(type: "date", nullable: true),
                filed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                arn = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                filed_figures_json = table.Column<string>(type: "jsonb", nullable: true),
                filed_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_return_periods", x => x.id);
                table.CheckConstraint("ck_gst_return_periods_filed", "status <> 3 OR (filed_at IS NOT NULL AND filed_on IS NOT NULL AND filed_by_user_id IS NOT NULL AND arn IS NOT NULL AND filed_figures_json IS NOT NULL AND filed_hash IS NOT NULL)");
                table.CheckConstraint("ck_gst_return_periods_period_kind", "period_kind IN (1, 2)");
                table.CheckConstraint("ck_gst_return_periods_prepared", "status <> 2 OR (prepared_at IS NOT NULL AND prepared_by_user_id IS NOT NULL AND prepared_hash IS NOT NULL)");
                table.CheckConstraint("ck_gst_return_periods_range", "period_end >= period_start AND extract(day from period_start) = 1");
                table.CheckConstraint("ck_gst_return_periods_return_type", "return_type IN (1, 2, 3)");
                table.CheckConstraint("ck_gst_return_periods_status", "status IN (1, 2, 3)");
                table.ForeignKey(
                    name: "fk_gst_return_periods_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gst_return_period_events",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                gst_return_period_id = table.Column<Guid>(type: "uuid", nullable: false),
                action = table.Column<int>(type: "integer", nullable: false),
                hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                arn = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_return_period_events", x => x.id);
                table.CheckConstraint("ck_gst_return_period_events_action", "action IN (1, 2, 3)");
                table.ForeignKey(
                    name: "fk_gst_return_period_events_gst_return_periods_gst_return_peri",
                    column: x => x.gst_return_period_id,
                    principalTable: "gst_return_periods",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_return_period_events_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_gst_return_period_events_gst_return_period_id",
            table: "gst_return_period_events",
            column: "gst_return_period_id");

        migrationBuilder.CreateIndex(
            name: "ix_gst_return_period_events_shop_id_gst_return_period_id_occur",
            table: "gst_return_period_events",
            columns: EventLookupColumns);

        migrationBuilder.CreateIndex(
            name: "ix_gst_return_periods_shop_id_gstin_return_type_period_start",
            table: "gst_return_periods",
            columns: PeriodIdentityColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_gst_return_periods_shop_id_period_start",
            table: "gst_return_periods",
            columns: PeriodStartColumns);

        migrationBuilder.Sql("""
            ALTER TABLE public.gst_return_periods ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_return_periods FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_return_periods_shop_isolation ON public.gst_return_periods
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            ALTER TABLE public.gst_return_period_events ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_return_period_events FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_return_period_events_shop_isolation ON public.gst_return_period_events
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);

            CREATE FUNCTION public.gst_return_period_events_reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'GST return period events are immutable' USING ERRCODE = '23514';
            END;
            $$;
            CREATE TRIGGER gst_return_period_events_immutable BEFORE UPDATE OR DELETE
                ON public.gst_return_period_events FOR EACH ROW
                EXECUTE FUNCTION public.gst_return_period_events_reject_mutation();
            CREATE TRIGGER gst_return_period_events_no_truncate BEFORE TRUNCATE
                ON public.gst_return_period_events FOR EACH STATEMENT
                EXECUTE FUNCTION public.gst_return_period_events_reject_mutation();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS gst_return_period_events_no_truncate ON public.gst_return_period_events;
            DROP TRIGGER IF EXISTS gst_return_period_events_immutable ON public.gst_return_period_events;
            DROP POLICY IF EXISTS gst_return_period_events_shop_isolation ON public.gst_return_period_events;
            DROP POLICY IF EXISTS gst_return_periods_shop_isolation ON public.gst_return_periods;
            """);

        migrationBuilder.DropTable(
            name: "gst_return_period_events");

        migrationBuilder.DropTable(
            name: "gst_return_periods");

        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS public.gst_return_period_events_reject_mutation();
            """);
    }
}
