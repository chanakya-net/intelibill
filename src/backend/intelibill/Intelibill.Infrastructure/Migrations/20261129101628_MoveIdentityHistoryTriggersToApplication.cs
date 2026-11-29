using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <summary>
/// Drops the identity history triggers whose rules now live in C#: every new membership is added through
/// <c>User.AddShopMembership</c>, which sets <c>RequiresOperatorRecovery</c>, and <c>ApplicationDbContext</c>
/// never writes that marker back to false when a stale user is saved.
/// </summary>
public partial class MoveIdentityHistoryTriggersToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER mark_identity_business_access ON public.shop_memberships;
            DROP FUNCTION public.mark_identity_business_access();

            DROP TRIGGER preserve_identity_business_history ON public.users;
            DROP FUNCTION public.preserve_identity_business_history();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
