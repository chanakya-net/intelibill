using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130151000_BillingChangeVersions")]
public sealed class BillingChangeVersionsMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.billing_change_versions (
            account_id uuid PRIMARY KEY, revision bigint NOT NULL,
            account_stamp uuid NOT NULL, owner_stamp uuid NOT NULL);
        CREATE TABLE public.billing_actor_change_versions(actor_id uuid PRIMARY KEY, stamp uuid NOT NULL);
        ALTER TABLE public.billing_actor_change_versions ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_actor_change_versions FORCE ROW LEVEL SECURITY;
        CREATE POLICY change_writer ON public.billing_actor_change_versions USING (current_setting('app.billing_change_writer',true)='on');
        CREATE POLICY actor_observer ON public.billing_actor_change_versions FOR SELECT USING (
            current_setting('app.billing_change_observer',true)='on'
            AND actor_id=nullif(current_setting('app.billing_actor_id',true),'')::uuid);
        CREATE TABLE public.billing_finance_cursor(singleton boolean PRIMARY KEY CHECK(singleton), revision bigint NOT NULL);
        INSERT INTO public.billing_finance_cursor VALUES(true,0);
        ALTER TABLE public.billing_change_versions ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_change_versions FORCE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_finance_cursor ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_finance_cursor FORCE ROW LEVEL SECURITY;
        CREATE POLICY change_writer ON public.billing_change_versions USING (current_setting('app.billing_change_writer',true)='on');
        CREATE POLICY change_writer ON public.billing_finance_cursor USING (current_setting('app.billing_change_writer',true)='on');
        CREATE POLICY account_reader ON public.billing_change_versions FOR SELECT USING (
            account_id=nullif(current_setting('app.billing_account_id',true),'')::uuid);
        CREATE POLICY finance_cursor_reader ON public.billing_finance_cursor FOR SELECT TO CURRENT_USER USING (true);
        CREATE FUNCTION public.billing_finance_change_revision(admin uuid, session_id uuid) RETURNS bigint
        LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
        BEGIN
            PERFORM public.require_billing_money_reader(admin,session_id);
            RETURN (SELECT revision FROM public.billing_finance_cursor WHERE singleton);
        END $$;
        REVOKE ALL ON FUNCTION public.billing_finance_change_revision(uuid,uuid) FROM PUBLIC;
        CREATE FUNCTION public.billing_account_change_revision(ac uuid) RETURNS bigint
        LANGUAGE sql STABLE SET search_path=pg_catalog AS $$
            SELECT coalesce((SELECT revision FROM public.billing_change_versions WHERE account_id=ac),0::bigint)
        $$;
        CREATE TABLE public.billing_catalogue_change_versions(
            development_fixture boolean PRIMARY KEY, stamp uuid NOT NULL DEFAULT gen_random_uuid());
        INSERT INTO public.billing_catalogue_change_versions(development_fixture) VALUES(true),(false);
        ALTER TABLE public.billing_catalogue_change_versions ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_catalogue_change_versions FORCE ROW LEVEL SECURITY;
        CREATE POLICY catalogue_manager ON public.billing_catalogue_change_versions
            USING(public.catalogue_manager_id() IS NOT NULL);
        CREATE POLICY catalogue_stamp_reader ON public.billing_catalogue_change_versions FOR SELECT USING(
            current_setting('app.billing_change_observer',true)='on'
            AND nullif(current_setting('app.billing_actor_id',true),'') IS NOT NULL);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE public.billing_catalogue_change_versions;
        DROP FUNCTION public.billing_finance_change_revision(uuid,uuid), public.billing_account_change_revision(uuid);
        DROP TABLE public.billing_finance_cursor, public.billing_change_versions, public.billing_actor_change_versions;
        """);
}
