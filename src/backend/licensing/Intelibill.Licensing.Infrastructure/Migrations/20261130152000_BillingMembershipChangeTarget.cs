using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130152000_BillingMembershipChangeTarget")]
public sealed class BillingMembershipChangeTarget : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION public.billing_removed_member_actor(operation uuid) RETURNS uuid
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $$
            SELECT m.merchant_user_id FROM public.billing_member_removals r
            JOIN public.billing_account_members m ON m.account_id=r.account_id AND m.id=r.member_id
            WHERE r.operation_key=operation
                AND r.actor_id=nullif(current_setting('app.billing_actor_id',true),'')::uuid
                AND r.account_id=nullif(current_setting('app.billing_account_id',true),'')::uuid
                AND public.billing_removal_owner(r.account_id,r.actor_id) IS NOT NULL
                AND has_table_privilege(session_user,'public.billing_member_removals','SELECT')
        $$;
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION public.billing_removed_member_actor(uuid);");
#pragma warning restore CA1062
}
