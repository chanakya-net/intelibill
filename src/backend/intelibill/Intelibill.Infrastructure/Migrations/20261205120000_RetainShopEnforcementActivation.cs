using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261205120000_RetainShopEnforcementActivation")]
public sealed class RetainShopEnforcementActivation : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION public.retain_shop_enforcement_activation() RETURNS trigger
            LANGUAGE plpgsql
            SET search_path TO 'pg_catalog'
            AS $$
        BEGIN
            IF TG_OP = 'DELETE' THEN
                IF OLD.enforcement_activated_at IS NOT NULL THEN
                    RAISE EXCEPTION 'Shop enforcement activation is immutable' USING ERRCODE = '55000';
                END IF;
                RETURN OLD;
            END IF;
            IF OLD.enforcement_activated_at IS NOT NULL
                AND NEW.enforcement_activated_at IS DISTINCT FROM OLD.enforcement_activated_at THEN
                RAISE EXCEPTION 'Shop enforcement activation is immutable' USING ERRCODE = '55000';
            END IF;
            RETURN NEW;
        END $$;

        CREATE TRIGGER retain_shop_enforcement_activation
            BEFORE UPDATE OR DELETE ON public.shop_license_states
            FOR EACH ROW
            EXECUTE FUNCTION public.retain_shop_enforcement_activation();

        CREATE OR REPLACE FUNCTION public.pending_shop_enforcement_activations()
            RETURNS TABLE(account_id uuid, shop_id uuid)
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path TO 'pg_catalog'
            AS $$
            SELECT s.account_id, s.shop_id
            FROM public.shop_license_states s
            WHERE s.enforcement_activated_at IS NULL
                AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
                AND nullif(current_setting('app.current_user_id', true), '') IS NULL
                AND nullif(current_setting('app.billing_account_id', true), '') IS NULL
                AND nullif(current_setting('app.entitlement_account_id', true), '') IS NULL
            ORDER BY s.shop_id
            LIMIT 20
        $$;

        REVOKE ALL ON FUNCTION public.pending_shop_enforcement_activations() FROM PUBLIC;
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION IF EXISTS public.pending_shop_enforcement_activations();
        DROP TRIGGER IF EXISTS retain_shop_enforcement_activation ON public.shop_license_states;
        DROP FUNCTION IF EXISTS public.retain_shop_enforcement_activation();
        """);
#pragma warning restore CA1062
}
