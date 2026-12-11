using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130150000_ShopDirectoryChangeCursor")]
public sealed class ShopDirectoryChangeCursor : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.shop_directory_cursor (
            singleton boolean PRIMARY KEY CHECK (singleton), revision bigint NOT NULL CHECK (revision >= 0)
        );
        INSERT INTO public.shop_directory_cursor VALUES (true, 0);
        ALTER TABLE public.shop_directory_cursor ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.shop_directory_cursor FORCE ROW LEVEL SECURITY;
        CREATE POLICY registration_receiver ON public.shop_directory_cursor
            USING (current_setting('app.registration_receiver',true)='on')
            WITH CHECK (current_setting('app.registration_receiver',true)='on');
        CREATE POLICY registration_reader ON public.shop_directory_cursor FOR SELECT USING (
            EXISTS (SELECT FROM public.admin_identities i JOIN public.admin_sessions s ON i.id=s.admin_id
                WHERE i.id=nullif(current_setting('app.registration_reader',true),'')::uuid
                AND s.id=nullif(current_setting('app.registration_session',true),'')::uuid
                AND (i.capabilities & 32)=32 AND i.deactivated_at IS NULL AND i.mfa_enrolled_at IS NOT NULL
                AND s.revoked_at IS NULL));
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE public.shop_directory_cursor;");
#pragma warning restore CA1062
}
