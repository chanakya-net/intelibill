using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddGstSupplyClass : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "supply_class",
            table: "services",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<int>(
            name: "supply_class",
            table: "items",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddCheckConstraint(
            name: "ck_services_supply_class",
            table: "services",
            sql: "supply_class BETWEEN 1 AND 4");

        migrationBuilder.AddCheckConstraint(
            name: "ck_items_supply_class",
            table: "items",
            sql: "supply_class BETWEEN 1 AND 4");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_services_supply_class",
            table: "services");

        migrationBuilder.DropCheckConstraint(
            name: "ck_items_supply_class",
            table: "items");

        migrationBuilder.DropColumn(
            name: "supply_class",
            table: "services");

        migrationBuilder.DropColumn(
            name: "supply_class",
            table: "items");
    }
}
