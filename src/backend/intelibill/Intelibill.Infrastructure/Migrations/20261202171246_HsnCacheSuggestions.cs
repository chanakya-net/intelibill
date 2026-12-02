using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class HsnCacheSuggestions : Migration
{
    // hsn_cache is a cache: every row can be fetched again from the HSN finder. Rows written in the other
    // shape cannot be converted (codes and rates used to be two unrelated lists), and a row left in place
    // would be read back as pairs with no code. Both directions therefore empty the table.
    private const string ClearCache = "DELETE FROM hsn_cache;";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(ClearCache);

        migrationBuilder.DropColumn(
            name: "hsn_codes",
            table: "hsn_cache");

        migrationBuilder.RenameColumn(
            name: "tax_scenarios",
            table: "hsn_cache",
            newName: "suggestions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(ClearCache);

        migrationBuilder.RenameColumn(
            name: "suggestions",
            table: "hsn_cache",
            newName: "tax_scenarios");

        migrationBuilder.AddColumn<List<string>>(
            name: "hsn_codes",
            table: "hsn_cache",
            type: "text[]",
            nullable: false);
    }
}
