using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddShopTallySettings : Migration
{
    private static readonly string[] MembershipPrincipalColumns = ["shop_id", "user_id"];
    private static readonly string[] UpdatedByIndexColumns = ["shop_id", "updated_by_user_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "shop_tally_settings",
            columns: table => new
            {
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                company_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_shop_tally_settings", x => x.shop_id);
                table.CheckConstraint("ck_shop_tally_settings_audit", "(updated_at IS NULL) = (updated_by_user_id IS NULL)");
                table.CheckConstraint("ck_shop_tally_settings_version", "version >= 0");
                table.ForeignKey(
                    name: "fk_shop_tally_settings_shop_memberships_shop_id_updated_by_use",
                    columns: x => new { x.shop_id, x.updated_by_user_id },
                    principalTable: "shop_memberships",
                    principalColumns: MembershipPrincipalColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_shop_tally_settings_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_shop_tally_settings_shop_id_updated_by_user_id",
            table: "shop_tally_settings",
            columns: UpdatedByIndexColumns);

        migrationBuilder.Sql("""
            ALTER TABLE public.shop_tally_settings ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_tally_settings FORCE ROW LEVEL SECURITY;
            CREATE POLICY shop_tally_settings_shop_isolation ON public.shop_tally_settings
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP POLICY IF EXISTS shop_tally_settings_shop_isolation ON public.shop_tally_settings;");

        migrationBuilder.DropTable(
            name: "shop_tally_settings");
    }
}
