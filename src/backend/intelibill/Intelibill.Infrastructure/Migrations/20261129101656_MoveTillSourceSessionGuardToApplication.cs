using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <summary>
/// Drops the open-session guard on till sources and movements. <c>TillPostingService</c> is their only writer:
/// <c>AcquireAsync</c> locks the session <c>FOR NO KEY UPDATE</c> in the posting transaction and reloads it, and
/// <c>AppendAsync</c> stages only for an open session acquired in that same transaction. The immutability
/// triggers (<c>till_reject_fact_mutation</c>, <c>till_guard_closed_session</c>) stay.
/// </summary>
public partial class MoveTillSourceSessionGuardToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER till_movements_open_session ON public.till_movements;
            DROP TRIGGER till_sources_open_session ON public.till_source_records;
            DROP FUNCTION public.till_guard_source_session();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
