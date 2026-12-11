using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130130000_MerchantBillingDescriptors")]
public sealed class MerchantBillingDescriptors : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE public.billing_account_members ADD COLUMN business_reference text NOT NULL
            DEFAULT public.random_billing_reference('MEM'),
            ADD CONSTRAINT billing_account_members_business_reference_key UNIQUE (business_reference),
            ADD CONSTRAINT billing_account_members_business_reference_format
                CHECK (business_reference ~ '^MEM-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$');
        ALTER TABLE public.subscription_coverage_terms ADD COLUMN business_reference text NOT NULL
            DEFAULT public.random_billing_reference('TRM'),
            ADD CONSTRAINT subscription_coverage_terms_business_reference_key UNIQUE (business_reference),
            ADD CONSTRAINT subscription_coverage_terms_business_reference_format
                CHECK (business_reference ~ '^TRM-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$');
        ALTER TABLE public.complimentary_grants ADD COLUMN business_reference text NOT NULL
            DEFAULT public.random_billing_reference('GRT'),
            ADD CONSTRAINT complimentary_grants_business_reference_key UNIQUE (business_reference),
            ADD CONSTRAINT complimentary_grants_business_reference_format
                CHECK (business_reference ~ '^GRT-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$');
        ALTER TABLE public.capacity_change_quotes ADD COLUMN business_reference text NOT NULL
            DEFAULT public.random_billing_reference('QTE'),
            ADD CONSTRAINT capacity_change_quotes_business_reference_key UNIQUE (business_reference),
            ADD CONSTRAINT capacity_change_quotes_business_reference_format
                CHECK (business_reference ~ '^QTE-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$');
        ALTER TABLE public.checkout_order_shops ADD COLUMN shop_reference varchar(13), ADD COLUMN city varchar(120);
        CREATE TABLE public.billing_member_display_names (
            member_id uuid PRIMARY KEY REFERENCES public.billing_account_members(id),
            account_id uuid NOT NULL REFERENCES public.billing_accounts(id),
            display_name varchar(80) NULL
        );
        ALTER TABLE public.billing_member_display_names ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_member_display_names FORCE ROW LEVEL SECURITY;
        CREATE POLICY member_name_read ON public.billing_member_display_names FOR SELECT USING (
            account_id = nullif(current_setting('app.billing_account_id',true),'')::uuid
            AND EXISTS (SELECT FROM public.billing_account_members m
                WHERE m.account_id = billing_member_display_names.account_id AND m.status = 1
                    AND m.merchant_user_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid)
        );
        CREATE POLICY own_member_name_insert ON public.billing_member_display_names FOR INSERT WITH CHECK (
            account_id = nullif(current_setting('app.billing_account_id',true),'')::uuid
            AND EXISTS (SELECT FROM public.billing_account_members m
                WHERE m.id = billing_member_display_names.member_id AND m.account_id = billing_member_display_names.account_id
                    AND m.status = 1 AND m.merchant_user_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid)
        );
        CREATE POLICY own_member_name_update ON public.billing_member_display_names FOR UPDATE USING (
            account_id = nullif(current_setting('app.billing_account_id',true),'')::uuid
            AND EXISTS (SELECT FROM public.billing_account_members m
                WHERE m.id = billing_member_display_names.member_id AND m.account_id = billing_member_display_names.account_id
                    AND m.status = 1 AND m.merchant_user_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid)
        );
        CREATE FUNCTION public.billing_member_descriptors(p_after uuid, p_target uuid)
        RETURNS TABLE(member_id uuid, role integer, revision integer, is_current boolean, reference text, display_name text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO 'pg_catalog' AS $$
            WITH scope AS (
                SELECT nullif(current_setting('app.billing_account_id', true), '')::uuid AS account_id,
                       nullif(current_setting('app.billing_actor_id', true), '')::uuid AS actor_id
            )
            SELECT m.id, m.role, m.revision, m.merchant_user_id = s.actor_id, m.business_reference, n.display_name::text
            FROM public.billing_account_members m CROSS JOIN scope s
            LEFT JOIN public.billing_member_display_names n ON n.member_id = m.id AND n.account_id = m.account_id
            WHERE has_table_privilege(session_user, 'public.billing_account_members', 'SELECT')
                AND m.account_id = s.account_id AND m.status = 1 AND m.id > p_after
                AND (p_target IS NULL OR (m.merchant_user_id = p_target AND m.role = 2))
                AND EXISTS (SELECT FROM public.billing_account_members caller
                    WHERE caller.account_id = s.account_id AND caller.merchant_user_id = s.actor_id
                        AND caller.status = 1 AND (p_target IS NULL OR caller.role = 1))
            ORDER BY m.id LIMIT 101
        $$;
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.billing_member_descriptors(uuid, uuid);
        DROP TABLE public.billing_member_display_names;
        ALTER TABLE public.checkout_order_shops DROP COLUMN shop_reference, DROP COLUMN city;
        ALTER TABLE public.capacity_change_quotes DROP COLUMN business_reference;
        ALTER TABLE public.complimentary_grants DROP COLUMN business_reference;
        ALTER TABLE public.subscription_coverage_terms DROP COLUMN business_reference;
        ALTER TABLE public.billing_account_members DROP COLUMN business_reference;
        """);
#pragma warning restore CA1062
}
