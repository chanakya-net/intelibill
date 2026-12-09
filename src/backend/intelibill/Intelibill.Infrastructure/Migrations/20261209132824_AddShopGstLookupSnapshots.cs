using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddShopGstLookupSnapshots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "shop_gst_lookup_snapshots",
            columns: table => new
            {
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                retrieved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                response_json = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_shop_gst_lookup_snapshots", x => x.shop_id);
                table.CheckConstraint("ck_shop_gst_lookup_snapshots_response_object", "jsonb_typeof(response_json) = 'object'");
                table.ForeignKey(
                    name: "fk_shop_gst_lookup_snapshots_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.Sql(
            """
            ALTER TABLE public.shop_gst_lookup_snapshots ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_gst_lookup_snapshots FORCE ROW LEVEL SECURITY;
            CREATE POLICY shop_gst_lookup_snapshots_shop_isolation ON public.shop_gst_lookup_snapshots
                USING (shop_id = NULLIF(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = NULLIF(current_setting('app.active_shop_id', true), '')::uuid);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "shop_gst_lookup_snapshots");
    }
}
