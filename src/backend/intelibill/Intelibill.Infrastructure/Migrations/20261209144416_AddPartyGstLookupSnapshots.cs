using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddPartyGstLookupSnapshots : Migration
{
    private static readonly string[] PartyKeyColumns = ["id", "shop_id"];
    private static readonly string[] CustomerReferenceColumns = ["customer_id", "shop_id"];
    private static readonly string[] SupplierReferenceColumns = ["supplier_id", "shop_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "ak_customers_id_shop_id",
            table: "customers",
            columns: PartyKeyColumns);

        migrationBuilder.CreateTable(
            name: "party_gst_lookup_snapshots",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                retrieved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                response_json = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_party_gst_lookup_snapshots", x => x.id);
                table.CheckConstraint("ck_party_gst_lookup_snapshots_one_party", "(customer_id IS NULL) <> (supplier_id IS NULL)");
                table.CheckConstraint("ck_party_gst_lookup_snapshots_response_object", "jsonb_typeof(response_json) = 'object'");
                table.ForeignKey(
                    name: "fk_party_gst_lookup_snapshots_customers",
                    columns: x => new { x.customer_id, x.shop_id },
                    principalTable: "customers",
                    principalColumns: PartyKeyColumns,
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_party_gst_lookup_snapshots_suppliers",
                    columns: x => new { x.supplier_id, x.shop_id },
                    principalTable: "suppliers",
                    principalColumns: PartyKeyColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_party_gst_lookup_snapshots_customer_id_shop_id",
            table: "party_gst_lookup_snapshots",
            columns: CustomerReferenceColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_party_gst_lookup_snapshots_shop_id",
            table: "party_gst_lookup_snapshots",
            column: "shop_id");

        migrationBuilder.CreateIndex(
            name: "ix_party_gst_lookup_snapshots_supplier_id_shop_id",
            table: "party_gst_lookup_snapshots",
            columns: SupplierReferenceColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            ALTER TABLE public.party_gst_lookup_snapshots ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.party_gst_lookup_snapshots FORCE ROW LEVEL SECURITY;
            CREATE POLICY party_gst_lookup_snapshots_shop_isolation ON public.party_gst_lookup_snapshots
                USING (shop_id = NULLIF(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = NULLIF(current_setting('app.active_shop_id', true), '')::uuid);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "party_gst_lookup_snapshots");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_customers_id_shop_id",
            table: "customers");
    }
}
