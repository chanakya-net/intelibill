using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AllowAuditSearchExportJobKind : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_export_jobs_kind",
            table: "export_jobs");

        migrationBuilder.AddCheckConstraint(
            name: "ck_export_jobs_kind",
            table: "export_jobs",
            sql: "kind BETWEEN 1 AND 9");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_export_jobs_kind",
            table: "export_jobs");

        migrationBuilder.AddCheckConstraint(
            name: "ck_export_jobs_kind",
            table: "export_jobs",
            sql: "kind BETWEEN 1 AND 8");
    }
}
