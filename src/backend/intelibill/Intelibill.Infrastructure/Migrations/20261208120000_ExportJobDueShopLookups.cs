using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Infrastructure.Migrations;

/// <summary>
/// Read-only entry points that let the export workers find the few shops with due export jobs, instead of
/// opening a transaction in every shop on every sweep. Each returns shop identifiers only, refuses any caller
/// that carries a shop or user context, and is executable only by roles granted it explicitly. The isolation
/// policy gains the owner read clause the baseline gives other worker-read tables, so these SECURITY DEFINER
/// functions can see across shops; writes still require the active shop.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261208120000_ExportJobDueShopLookups")]
public sealed class ExportJobDueShopLookups : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP POLICY export_jobs_shop_isolation ON public.export_jobs;
        DO $owner$ BEGIN
            EXECUTE format(
                $policy$CREATE POLICY export_jobs_shop_isolation ON public.export_jobs
                    USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid OR CURRENT_USER = %L::name)
                    WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)$policy$,
                current_user);
        END $owner$;

        CREATE FUNCTION public.claimable_export_job_shops(p_now timestamptz, p_after uuid)
            RETURNS TABLE(shop_id uuid)
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path TO 'pg_catalog'
            AS $$
            SELECT DISTINCT j.shop_id
            FROM public.export_jobs j
            WHERE (j.state = 1 OR (j.state = 2 AND j.lease_expires_at <= p_now))
                AND j.shop_id > p_after
                AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
                AND nullif(current_setting('app.current_user_id', true), '') IS NULL
            ORDER BY j.shop_id
            LIMIT 100
        $$;

        CREATE FUNCTION public.expired_export_job_shops(p_now timestamptz, p_after uuid)
            RETURNS TABLE(shop_id uuid)
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path TO 'pg_catalog'
            AS $$
            SELECT DISTINCT j.shop_id
            FROM public.export_jobs j
            WHERE j.state = 3
                AND j.expires_at IS NOT NULL
                AND j.expires_at <= p_now
                AND j.shop_id > p_after
                AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
                AND nullif(current_setting('app.current_user_id', true), '') IS NULL
            ORDER BY j.shop_id
            LIMIT 100
        $$;

        REVOKE ALL ON FUNCTION public.claimable_export_job_shops(timestamptz, uuid) FROM PUBLIC;
        REVOKE ALL ON FUNCTION public.expired_export_job_shops(timestamptz, uuid) FROM PUBLIC;
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION IF EXISTS public.expired_export_job_shops(timestamptz, uuid);
        DROP FUNCTION IF EXISTS public.claimable_export_job_shops(timestamptz, uuid);
        DROP POLICY export_jobs_shop_isolation ON public.export_jobs;
        CREATE POLICY export_jobs_shop_isolation ON public.export_jobs
            USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
            WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
        """);
#pragma warning restore CA1062
}
