using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowContactProofRateBucket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_bootstrap_rate_bucket",
                table: "bootstrap_rate_buckets");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bootstrap_rate_bucket",
                table: "bootstrap_rate_buckets",
                sql: "id BETWEEN 1 AND 6 AND attempts >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The contact proof window is disposable state; the narrower constraint cannot hold its row.
            migrationBuilder.Sql("DELETE FROM public.bootstrap_rate_buckets WHERE id = 6;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bootstrap_rate_bucket",
                table: "bootstrap_rate_buckets");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bootstrap_rate_bucket",
                table: "bootstrap_rate_buckets",
                sql: "id BETWEEN 1 AND 5 AND attempts >= 0");
        }
    }
}
