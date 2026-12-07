using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class SupplierGstProfile : Migration
{
    private static readonly string[] SupplierGstinColumns = ["shop_id", "gstin"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "gstin",
            table: "suppliers",
            type: "character varying(15)",
            maxLength: 15,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "legal_name",
            table: "suppliers",
            type: "character varying(180)",
            maxLength: 180,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "pan",
            table: "suppliers",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "registration_type",
            table: "suppliers",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "UNREGISTERED");

        migrationBuilder.AddColumn<string>(
            name: "state_code",
            table: "suppliers",
            type: "character varying(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "registration_type",
            table: "customers",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "uin",
            table: "customers",
            type: "character varying(15)",
            maxLength: 15,
            nullable: true);

        BackfillStateCodes(migrationBuilder);

        migrationBuilder.DropColumn(
            name: "state",
            table: "suppliers");

        migrationBuilder.CreateIndex(
            name: "ux_suppliers_shop_gstin",
            table: "suppliers",
            columns: SupplierGstinColumns,
            unique: true,
            filter: "gstin IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_suppliers_gstin_required",
            table: "suppliers",
            sql: "(registration_type IN ('REGULAR', 'COMPOSITION', 'SEZ')) = (gstin IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_suppliers_overseas_gst_profile",
            table: "suppliers",
            sql: "CASE WHEN registration_type = 'OVERSEAS' THEN state_code IS NOT DISTINCT FROM '96' AND pan IS NULL "
                + "ELSE state_code IS DISTINCT FROM '96' END");

        migrationBuilder.AddCheckConstraint(
            name: "ck_suppliers_registration_type",
            table: "suppliers",
            sql: "registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED', 'OVERSEAS', 'SEZ')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_customers_registration_gstin",
            table: "customers",
            sql: "CASE WHEN registration_type = 'UIN' THEN uin IS NOT NULL AND gstin IS NULL "
                + "ELSE uin IS NULL AND (registration_type IS NULL OR "
                + "(registration_type <> 'UNREGISTERED') = (gstin IS NOT NULL)) END");

        migrationBuilder.AddCheckConstraint(
            name: "ck_customers_registration_type",
            table: "customers",
            sql: "registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED', 'UIN', 'SEZ')");
    }

    private static void BackfillStateCodes(MigrationBuilder migrationBuilder)
    {
        // The schema owner needs to see all supplier rows during this transactional data migration.
        migrationBuilder.Sql("""
            ALTER TABLE suppliers NO FORCE ROW LEVEL SECURITY;

            UPDATE suppliers
            SET state_code = codes.code
            FROM (VALUES
                    ('01', 'jammu and kashmir'),
                    ('02', 'himachal pradesh'),
                    ('03', 'punjab'),
                    ('04', 'chandigarh'),
                    ('05', 'uttarakhand'),
                    ('06', 'haryana'),
                    ('07', 'delhi'),
                    ('08', 'rajasthan'),
                    ('09', 'uttar pradesh'),
                    ('10', 'bihar'),
                    ('11', 'sikkim'),
                    ('12', 'arunachal pradesh'),
                    ('13', 'nagaland'),
                    ('14', 'manipur'),
                    ('15', 'mizoram'),
                    ('16', 'tripura'),
                    ('17', 'meghalaya'),
                    ('18', 'assam'),
                    ('19', 'west bengal'),
                    ('20', 'jharkhand'),
                    ('21', 'odisha'),
                    ('22', 'chhattisgarh'),
                    ('23', 'madhya pradesh'),
                    ('24', 'gujarat'),
                    ('26', 'dadra and nagar haveli and daman and diu'),
                    ('27', 'maharashtra'),
                    ('29', 'karnataka'),
                    ('30', 'goa'),
                    ('31', 'lakshadweep'),
                    ('32', 'kerala'),
                    ('33', 'tamil nadu'),
                    ('34', 'puducherry'),
                    ('35', 'andaman and nicobar islands'),
                    ('36', 'telangana'),
                    ('37', 'andhra pradesh'),
                    ('38', 'ladakh')
            ) AS codes(code, name)
            WHERE NOT is_system
              AND (lower(btrim(suppliers.state)) = codes.name OR btrim(suppliers.state) = codes.code);

            ALTER TABLE suppliers FORCE ROW LEVEL SECURITY;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_suppliers_shop_gstin",
            table: "suppliers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_suppliers_gstin_required",
            table: "suppliers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_suppliers_overseas_gst_profile",
            table: "suppliers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_suppliers_registration_type",
            table: "suppliers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_customers_registration_gstin",
            table: "customers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_customers_registration_type",
            table: "customers");

        migrationBuilder.DropColumn(
            name: "gstin",
            table: "suppliers");

        migrationBuilder.DropColumn(
            name: "legal_name",
            table: "suppliers");

        migrationBuilder.DropColumn(
            name: "pan",
            table: "suppliers");

        migrationBuilder.DropColumn(
            name: "registration_type",
            table: "suppliers");

        migrationBuilder.DropColumn(
            name: "state_code",
            table: "suppliers");

        migrationBuilder.DropColumn(
            name: "uin",
            table: "customers");

        migrationBuilder.DropColumn(
            name: "registration_type",
            table: "customers");

        migrationBuilder.AddColumn<string>(
            name: "state",
            table: "suppliers",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);
    }
}
