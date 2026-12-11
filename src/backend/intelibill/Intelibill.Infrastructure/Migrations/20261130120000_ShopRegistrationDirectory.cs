using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261130120000_ShopRegistrationDirectory")]
public sealed class ShopRegistrationDirectory : Migration
{
    private const string Tenant = "shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid";
    private const string Worker = """
        current_setting('app.registration_worker', true) = 'on'
        AND nullif(current_setting('app.active_shop_id', true), '') IS NULL
        AND nullif(current_setting('app.current_user_id', true), '') IS NULL
        """;

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql($"""
        CREATE TABLE public.shop_registrations (
            shop_id uuid PRIMARY KEY REFERENCES public.shops(id),
            shop_reference varchar(13) UNIQUE NOT NULL,
            revision bigint NOT NULL CHECK (revision > 0),
            ack_revision bigint NOT NULL DEFAULT 0 CHECK (ack_revision BETWEEN 0 AND revision)
        );
        CREATE TABLE public.shop_registration_outbox (
            event_id uuid PRIMARY KEY,
            shop_id uuid NOT NULL REFERENCES public.shop_registrations(shop_id),
            revision bigint NOT NULL CHECK (revision > 0),
            payload bytea NOT NULL CHECK (octet_length(payload) BETWEEN 1 AND 8192),
            digest varchar(64) NOT NULL,
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            due_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            lease uuid,
            attempts integer NOT NULL DEFAULT 0 CHECK (attempts BETWEEN 0 AND 12),
            state text NOT NULL DEFAULT 'Pending' CHECK (state IN ('Pending','Delivered','NeedsReview')),
            UNIQUE (shop_id, revision)
        );
        CREATE TRIGGER retain_registration_reference BEFORE UPDATE OF shop_id,shop_reference OR DELETE
            ON public.shop_registrations FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
        CREATE TRIGGER retain_registration_payload BEFORE UPDATE OF event_id,shop_id,revision,payload,digest,created_at OR DELETE
            ON public.shop_registration_outbox FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
        CREATE INDEX shop_registration_due ON public.shop_registration_outbox(due_at, event_id) WHERE state = 'Pending';
        ALTER TABLE public.shop_registrations ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.shop_registrations FORCE ROW LEVEL SECURITY;
        ALTER TABLE public.shop_registration_outbox ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.shop_registration_outbox FORCE ROW LEVEL SECURITY;
        CREATE POLICY shop_write ON public.shop_registrations USING ({Tenant}) WITH CHECK ({Tenant});
        CREATE POLICY my_memberships ON public.shop_registrations FOR SELECT USING (
            EXISTS (SELECT FROM public.shop_memberships m WHERE m.shop_id = shop_registrations.shop_id
                AND m.user_id = nullif(current_setting('app.current_user_id', true), '')::uuid AND m.status = 'Active'));
        CREATE POLICY shop_append ON public.shop_registration_outbox FOR INSERT WITH CHECK ({Tenant});
        CREATE POLICY directory_worker ON public.shop_registrations USING ({Worker}) WITH CHECK ({Worker});
        CREATE POLICY directory_worker ON public.shop_registration_outbox USING ({Worker}) WITH CHECK ({Worker});
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE public.shop_registration_outbox, public.shop_registrations");
#pragma warning restore CA1062
}
