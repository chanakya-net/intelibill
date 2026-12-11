using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130120000_RegisteredShopDirectory")]
public sealed class RegisteredShopDirectory : Migration
{
    private const string Receiver = "current_setting('app.registration_receiver', true) = 'on'";

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($"""
            ALTER TABLE public.admin_identities DROP CONSTRAINT ck_admin_capabilities;
            ALTER TABLE public.admin_identities ADD CONSTRAINT ck_admin_capabilities CHECK (capabilities BETWEEN 0 AND 63);
            CREATE TABLE public.registered_shops (
                shop_id uuid PRIMARY KEY, shop_reference varchar(13) UNIQUE NOT NULL,
                revision bigint NOT NULL CHECK (revision > 0), name varchar(120) NOT NULL, city varchar(120) NOT NULL,
                normalized_name text COLLATE "C" GENERATED ALWAYS AS (lower(normalize(name))) STORED
            );
            CREATE INDEX registered_shop_names ON public.registered_shops(normalized_name, shop_id);
            CREATE TABLE public.shop_registration_inbox (
                event_id uuid PRIMARY KEY, shop_id uuid NOT NULL, revision bigint NOT NULL, digest varchar(64) NOT NULL,
                UNIQUE (shop_id, revision)
            );
            CREATE TABLE public.shop_registration_conflicts (
                event_id uuid NOT NULL, shop_id uuid NOT NULL, revision bigint NOT NULL, digest varchar(64) NOT NULL,
                received_at timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY (event_id, digest)
            );
            ALTER TABLE public.registered_shops ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.registered_shops FORCE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_registration_inbox ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_registration_inbox FORCE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_registration_conflicts ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.shop_registration_conflicts FORCE ROW LEVEL SECURITY;
            CREATE TRIGGER retain_registration_receipts BEFORE UPDATE OR DELETE ON public.shop_registration_inbox
                FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
            CREATE TRIGGER retain_registration_quarantine BEFORE UPDATE OR DELETE ON public.shop_registration_conflicts
                FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
            CREATE POLICY registration_receiver ON public.registered_shops USING ({Receiver}) WITH CHECK ({Receiver});
            CREATE POLICY registration_receiver ON public.shop_registration_inbox USING ({Receiver}) WITH CHECK ({Receiver});
            CREATE POLICY registration_receiver ON public.shop_registration_conflicts USING ({Receiver}) WITH CHECK ({Receiver});
            CREATE POLICY registration_reader ON public.registered_shops FOR SELECT USING (
                EXISTS (SELECT FROM public.admin_identities i JOIN public.admin_sessions s ON i.id = s.admin_id
                    WHERE i.id = nullif(current_setting('app.registration_reader',true),'')::uuid
                        AND s.id = nullif(current_setting('app.registration_session',true),'')::uuid
                        AND (i.capabilities & 32) = 32 AND i.deactivated_at IS NULL AND i.mfa_enrolled_at IS NOT NULL
                        AND s.revoked_at IS NULL));
            CREATE POLICY affiliated_shop_label ON public.registered_shops FOR SELECT USING (
                EXISTS (SELECT FROM public.current_shop_affiliations a WHERE a.shop_id = registered_shops.shop_id
                    AND a.account_id = nullif(current_setting('app.billing_account_id', true),'')::uuid));
            CREATE POLICY lookup_shop_label ON public.registered_shops FOR SELECT TO CURRENT_USER USING (
                current_setting('app.billing_lookup',true)='on');
            CREATE OR REPLACE VIEW public.billing_lookup_shop_labels WITH (security_invoker=true) AS
                SELECT a.account_id,a.shop_id,coalesce(d.name,a.shop_name)::text AS name,d.shop_reference::text AS reference,a.request_id
                FROM public.current_shop_affiliations a LEFT JOIN public.registered_shops d ON d.shop_id=a.shop_id;
            """);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE VIEW public.billing_lookup_shop_labels WITH (security_invoker=true) AS
            SELECT a.account_id,a.shop_id,a.shop_name::text AS name,NULL::text AS reference,a.request_id
            FROM public.current_shop_affiliations a;
        DROP TABLE public.shop_registration_conflicts, public.shop_registration_inbox, public.registered_shops;
        ALTER TABLE public.admin_identities DROP CONSTRAINT ck_admin_capabilities;
        ALTER TABLE public.admin_identities ADD CONSTRAINT ck_admin_capabilities CHECK (capabilities BETWEEN 0 AND 31);
        """);
#pragma warning restore CA1062
}
