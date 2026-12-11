using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130110000_ReadableBillingReferences")]
public sealed class ReadableBillingReferences : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION public.random_billing_reference(prefix text) RETURNS text
            LANGUAGE sql VOLATILE SET search_path = pg_catalog AS $$
              SELECT prefix || '-' || left(digits,4) || '-' || right(digits,4)
              FROM (SELECT translate(left(encode(uuid_send(gen_random_uuid()),'base64'),8),
                'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/',
                repeat('0123456789ABCDEFGHJKMNPQRSTVWXYZ',2)) AS digits OFFSET 0) code
            $$;
            """);
        foreach (var (table, prefix) in ReferenceTables)
        {
#pragma warning disable IB1001 // Preserve the exact SQL emitted by existing migrations.
            migrationBuilder.Sql($$"""
                ALTER TABLE public.{{table}} ADD COLUMN business_reference text NOT NULL DEFAULT public.random_billing_reference('{{prefix}}'),
                    ADD CONSTRAINT {{table}}_business_reference_key UNIQUE (business_reference),
                    ADD CONSTRAINT {{table}}_business_reference_format
                        CHECK (business_reference ~ '^{{prefix}}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$');
                CREATE TRIGGER retain_business_reference BEFORE UPDATE OF business_reference ON public.{{table}}
                    FOR EACH ROW WHEN (OLD.business_reference IS DISTINCT FROM NEW.business_reference)
                    EXECUTE FUNCTION public.retain_entitlement_evidence();
                """);
#pragma warning restore IB1001
        }
        migrationBuilder.Sql("""
            CREATE INDEX billing_account_name_seek ON public.billing_accounts ((lower(normalize(name)) COLLATE "C"), id);
            CREATE INDEX checkout_order_amount_seek ON public.checkout_orders (account_id, amount_paise, created_at DESC, order_id DESC);
            CREATE INDEX checkout_order_history_seek ON public.checkout_orders (account_id, created_at DESC, order_id DESC);
            """);
        foreach (var table in ProviderTables)
        {
            migrationBuilder.Sql($"""
                CREATE POLICY billing_lookup_owner_read ON public.{table} FOR SELECT TO CURRENT_USER
                USING (current_setting('app.billing_lookup',true) = 'on');
                """);
        }
        migrationBuilder.Sql("""
            CREATE VIEW public.billing_lookup_shop_labels WITH (security_invoker=true) AS
            SELECT a.account_id,a.shop_id,a.shop_name::text AS name,NULL::text AS reference,a.request_id
            FROM public.current_shop_affiliations a;
            """);
#pragma warning disable IB1001 // Preserve the exact SQL emitted by existing migrations.
        migrationBuilder.Sql("""
            CREATE TABLE public.reopening_owner_consents (
              closure_id uuid NOT NULL, shop_id uuid NOT NULL, account_id uuid NOT NULL, affiliation_id uuid NOT NULL,
              membership_id uuid NOT NULL, owner_version bigint NOT NULL CHECK(owner_version>=0),
              actor_id uuid NOT NULL, operation_key uuid NOT NULL, display_name text NOT NULL CHECK(length(display_name) BETWEEN 1 AND 120),
              consented_at timestamptz NOT NULL, business_reference text NOT NULL DEFAULT public.random_billing_reference('CNS'),
              PRIMARY KEY(closure_id,shop_id,actor_id,membership_id,owner_version), UNIQUE(business_reference),
              CHECK(business_reference ~ '^CNS-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$'),
              FOREIGN KEY(closure_id,shop_id) REFERENCES public.operational_closure_targets(closure_id,shop_id));
            CREATE TRIGGER retain_rows BEFORE UPDATE OR DELETE ON public.reopening_owner_consents
              FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
            CREATE TRIGGER retain_table BEFORE TRUNCATE ON public.reopening_owner_consents
              FOR EACH STATEMENT EXECUTE FUNCTION public.retain_entitlement_evidence();
            ALTER TABLE public.reopening_owner_consents ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.reopening_owner_consents FORCE ROW LEVEL SECURITY;
            CREATE POLICY reopening_consent_read ON public.reopening_owner_consents FOR SELECT USING (
              account_id=nullif(current_setting('app.billing_account_id',true),'')::uuid AND (
                actor_id=nullif(current_setting('app.billing_actor_id',true),'')::uuid OR
                shop_id=nullif(current_setting('app.status_shop_id',true),'')::uuid));
            CREATE POLICY reopening_consent_write ON public.reopening_owner_consents FOR INSERT WITH CHECK (
              account_id=nullif(current_setting('app.billing_account_id',true),'')::uuid AND
              actor_id=nullif(current_setting('app.billing_actor_id',true),'')::uuid);
            """);
#pragma warning restore IB1001
        migrationBuilder.Sql("""
            CREATE FUNCTION public.billing_lookup_shop_eligible(ac uuid, shop uuid, affiliation uuid, purpose text)
            RETURNS boolean LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
              SELECT CASE purpose
                WHEN 'device-permits' THEN EXISTS (SELECT FROM public.offline_device_observations d
                  WHERE d.account_id=ac AND d.shop_id=shop AND d.affiliation_request_id=affiliation)
                WHEN 'reopening' THEN EXISTS (SELECT FROM public.active_operational_closure_targets c
                  WHERE c.account_id=ac AND c.shop_id=shop AND c.affiliation_request_id=affiliation)
                WHEN 'trial-extension' THEN EXISTS (SELECT FROM public.trial_history t WHERE t.account_id=ac AND t.shop_id=shop)
                ELSE true END
            $$;
            """);
        migrationBuilder.Sql(OrderRead);
        migrationBuilder.Sql(ProviderRead);
    }
#pragma warning restore CA1062

    private static readonly (string Table, string Prefix)[] ReferenceTables =
    [
        ("billing_accounts", "ACC"), ("checkout_orders", "ORD"), ("verified_payments", "PAY"),
        ("manual_payment_receipts", "MAN"), ("payment_confirmations", "RCT"), ("refund_requests", "REF"),
    ];

    private static readonly string[] ProviderTables =
    [
        "billing_accounts", "checkout_orders", "checkout_order_acceptances", "payment_confirmations",
        "payment_attempts", "payment_fulfilments", "shop_affiliations", "coverage_transfer_bindings", "offline_device_observations",
        "manual_payment_receipts", "service_restoration_adjustments", "operational_closure_targets",
        "operational_closure_reopenings", "trial_history", "payment_events", "payment_attempt_sessions",
        "payment_routing_events", "refund_approvals", "operational_restrictions", "operational_restriction_releases",
    ];

#pragma warning disable IB1001 // Preserve the exact SQL emitted by existing migrations.
    private const string OrderRead = """
        CREATE FUNCTION public.billing_lookup_orders(ac uuid, actor uuid, purpose text, query text, seek_at timestamptz,
            seek_id uuid, amount bigint, billing_date date, state_filter text, evaluated timestamptz)
        RETURNS TABLE(id uuid, name text, reference text, amount_paise bigint, currency text, created_at timestamptz, state text)
        LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
          SELECT s.order_id, s.plan, s.business_reference, s.amount_paise, s.currency, s.created_at, s.stage
          FROM (
            SELECT q.order_id, q.snapshot->>'planName' AS plan, q.business_reference, q.amount_paise,
              q.snapshot->>'currency' AS currency, q.created_at,
              CASE WHEN paid.confirmed THEN 'Verified' WHEN events.failed THEN 'Failed'
                WHEN attempt.attempt_id IS NOT NULL AND (session.provider_order_reference IS NULL OR events.pending OR routing.kind='Unavailable')
                  THEN 'PendingVerification'
                WHEN attempt.attempt_id IS NOT NULL THEN 'AwaitingPayment'
                WHEN accepted.order_id IS NOT NULL THEN 'Accepted' WHEN evaluated >= q.expires_at THEN 'Expired'
                ELSE 'Quoted' END AS stage
            FROM public.checkout_orders q
            LEFT JOIN public.checkout_order_acceptances accepted USING(account_id,order_id)
            CROSS JOIN LATERAL (SELECT EXISTS(SELECT FROM public.payment_confirmations r
              WHERE r.account_id=ac AND r.order_id=q.order_id) AS confirmed) paid
            LEFT JOIN public.payment_attempts attempt ON attempt.account_id=ac AND attempt.order_id=q.order_id
            LEFT JOIN public.payment_attempt_sessions session ON session.account_id=ac AND session.attempt_id=attempt.attempt_id
            LEFT JOIN LATERAL (SELECT r.kind FROM public.payment_routing_events r WHERE r.account_id=ac
              AND r.attempt_id=attempt.attempt_id ORDER BY r.sequence DESC LIMIT 1) routing ON true
            LEFT JOIN LATERAL (SELECT bool_or(e.kind='CheckoutFailed') AS failed,
              max(e.sequence) FILTER (WHERE e.kind='VerificationRequested') >
                coalesce(max(e.sequence) FILTER (WHERE e.kind='ResumeConfirmed'),0) AS pending
              FROM public.payment_events e WHERE e.attempt_id=attempt.attempt_id) events ON true
            WHERE q.account_id=ac AND (seek_id IS NULL OR (q.created_at,q.order_id)<(seek_at,seek_id))
              AND (amount IS NULL OR q.amount_paise=amount)
              AND (billing_date IS NULL OR (q.created_at >= billing_date::timestamp AT TIME ZONE 'Asia/Kolkata'
                AND q.created_at < (billing_date + 1)::timestamp AT TIME ZONE 'Asia/Kolkata'))
              AND (actor IS NULL OR (
                (NOT q.snapshot ? 'increase' OR EXISTS (SELECT FROM public.capacity_change_quotes c
                  JOIN public.billing_account_members m USING(account_id) WHERE c.account_id=ac AND c.quote_id=q.order_id
                    AND c.actor_id=actor AND m.merchant_user_id=actor AND m.status=1 AND m.role=1))
                AND (NOT q.snapshot ? 'reduction' OR EXISTS (SELECT FROM public.billing_account_members m
                  WHERE m.account_id=ac AND m.merchant_user_id=actor AND m.status=1 AND m.role=1))))
              AND CASE purpose WHEN 'history' THEN actor IS NOT NULL
                WHEN 'manual-payment' THEN accepted.order_id IS NOT NULL
                WHEN 'documents' THEN accepted.order_id IS NOT NULL
                WHEN 'refund' THEN EXISTS (SELECT FROM public.payment_confirmations c
                  WHERE c.account_id=ac AND c.order_id=q.order_id AND (c.facts->'receipt'->>'amountPaise')::bigint >
                    public.refund_receipt_occupied_paise(c.account_id,c.confirmation_id))
                WHEN 'service-restoration' THEN EXISTS(SELECT FROM public.payment_fulfilments f
                  WHERE f.account_id=ac AND f.order_id=q.order_id) AND NOT EXISTS (
                    SELECT FROM public.service_restoration_adjustments x WHERE x.account_id=ac AND x.order_id=q.order_id)
                ELSE false END
          ) s
          WHERE (query='' OR starts_with(lower(normalize(s.plan)),lower(normalize(query))) OR s.order_id::text=query OR s.business_reference=upper(query))
            AND (state_filter IS NULL OR s.stage=state_filter)
          ORDER BY s.created_at DESC, s.order_id DESC LIMIT 26
        $$;
        """;
#pragma warning restore IB1001

#pragma warning disable IB1001 // Preserve the exact SQL emitted by existing migrations.
    private const string ProviderRead = """
        CREATE FUNCTION public.provider_billing_lookup(admin uuid, session_id uuid, kind text, ac uuid, purpose text, query text,
            seek_name text, seek_at timestamptz, seek_id uuid, amount bigint, billing_date date, state_filter text, evaluated timestamptz)
        RETURNS TABLE(id uuid, name text, reference text, amount_paise bigint, currency text, created_at timestamptz, state text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $$
        DECLARE caps integer; allowed integer;
        BEGIN
          caps := public.require_access_attention_reader(admin,session_id);
          allowed := CASE purpose
            WHEN 'account-status' THEN 7 WHEN 'timeline' THEN 15 WHEN 'device-permits' THEN 13 WHEN 'suspension' THEN 9
            WHEN 'access-attention' THEN 15 WHEN 'reopening' THEN 4 WHEN 'trial-extension' THEN 4
            WHEN 'complimentary-grant' THEN 4 WHEN 'service-restoration' THEN 4 WHEN 'coverage-review' THEN 4
            WHEN 'manual-payment' THEN 2 WHEN 'documents' THEN 2 WHEN 'refund' THEN 2
            WHEN 'finance-attention' THEN 2 WHEN 'money-report' THEN 2 ELSE 0 END;
          IF (caps & allowed)=0 OR length(query)>100 THEN RETURN; END IF;
          PERFORM set_config('app.billing_lookup','on',true);
          IF kind='order-descriptor' AND ac IS NOT NULL AND (caps & 2)<>0 AND
              purpose IN ('money-report','finance-attention','timeline') THEN
            RETURN QUERY SELECT q.order_id,q.snapshot->>'planName',q.business_reference,NULL::bigint,NULL::text,NULL::timestamptz,NULL::text
            FROM public.checkout_orders q WHERE q.account_id=ac AND q.order_id::text=query LIMIT 1;
          ELSIF kind IN ('orders','order-descriptor') AND ac IS NOT NULL THEN
            RETURN QUERY SELECT * FROM public.billing_lookup_orders(ac,NULL,purpose,query,seek_at,seek_id,
              amount,billing_date,state_filter,evaluated);
          ELSIF kind='accounts' AND ac IS NULL THEN
            RETURN QUERY SELECT a.id, a.name::text, a.business_reference, NULL::bigint, NULL::text, NULL::timestamptz, NULL::text
            FROM public.billing_accounts a
            WHERE (((caps & 2)<>0 AND purpose IN ('refund','documents','manual-payment','money-report','finance-attention'))
              OR (purpose='access-attention' AND a.id IN (
                SELECT f.account_id FROM public.access_attention_facts(admin,session_id,NULL,NULL,NULL,evaluated,NULL,NULL) f))
              OR (purpose IN ('account-status','timeline','suspension') AND (caps & 6)=0 AND (
                a.business_reference=upper(query) OR EXISTS (SELECT FROM public.active_operational_restrictions r WHERE r.account_id=a.id)
                OR (purpose<>'suspension' AND EXISTS (SELECT FROM public.offline_device_observations d
                  JOIN public.current_shop_affiliations a1 ON a1.account_id=d.account_id AND a1.shop_id=d.shop_id
                    AND a1.request_id=d.affiliation_request_id WHERE d.account_id=a.id))))
              OR (purpose<>'access-attention' AND (purpose NOT IN ('account-status','timeline','suspension') OR (caps & 6)<>0)
                AND EXISTS (
              SELECT FROM public.current_shop_affiliations f WHERE f.account_id=a.id AND
                public.billing_lookup_shop_eligible(f.account_id,f.shop_id,f.request_id,purpose))))
              AND (query='' OR starts_with(lower(normalize(a.name)),lower(normalize(query))) OR a.id::text=query OR a.business_reference=upper(query))
              AND (seek_id IS NULL OR (lower(normalize(a.name)) COLLATE "C",a.id)>(lower(normalize(seek_name)) COLLATE "C",seek_id))
            ORDER BY lower(normalize(a.name)) COLLATE "C",a.id LIMIT 26;
          ELSIF kind='shops' AND ac IS NOT NULL AND purpose IN ('device-permits','account-status','suspension',
              'trial-extension','complimentary-grant','reopening','coverage-review','service-restoration','timeline') THEN
            RETURN QUERY SELECT a.shop_id, a.name, a.reference, NULL::bigint, NULL::text, NULL::timestamptz, NULL::text
            FROM public.billing_lookup_shop_labels a WHERE a.account_id=ac
              AND public.billing_lookup_shop_eligible(a.account_id,a.shop_id,a.request_id,purpose)
              AND (purpose NOT IN ('account-status','timeline','suspension') OR (caps & 6)<>0 OR EXISTS (
                SELECT FROM public.active_operational_restrictions r WHERE r.account_id=ac AND (r.shop_id=a.shop_id OR r.shop_id IS NULL))
                OR (purpose<>'suspension' AND EXISTS (SELECT FROM public.offline_device_observations d
                  WHERE d.account_id=ac AND d.shop_id=a.shop_id AND d.affiliation_request_id=a.request_id)))
              AND (starts_with(lower(normalize(a.name)),lower(normalize(query))) OR a.shop_id::text=query OR a.reference=upper(query))
              AND (seek_id IS NULL OR (lower(normalize(a.name)) COLLATE "C",a.shop_id)>(lower(normalize(seek_name)) COLLATE "C",seek_id))
            ORDER BY lower(normalize(a.name)) COLLATE "C",a.shop_id LIMIT 26;
          END IF;
          PERFORM set_config('app.billing_lookup','',true);
        END $$;
        REVOKE ALL ON FUNCTION public.provider_billing_lookup(uuid,uuid,text,uuid,text,text,text,timestamptz,uuid,bigint,date,text,timestamptz)
            FROM PUBLIC;
        """;
#pragma warning restore IB1001

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in ReferenceTables.Select(source => source.Table).Append("reopening_owner_consents"))
        {
            migrationBuilder.Sql($"""
                ALTER TABLE public.{table} NO FORCE ROW LEVEL SECURITY;
                DO $$ BEGIN
                    IF EXISTS (SELECT FROM public.{table}) THEN
                        RAISE EXCEPTION 'Readable billing evidence must be retained' USING ERRCODE = '55000';
                    END IF;
                END $$;
                ALTER TABLE public.{table} FORCE ROW LEVEL SECURITY;
                """);
        }
        migrationBuilder.Sql("""
            DROP FUNCTION public.provider_billing_lookup(uuid,uuid,text,uuid,text,text,text,timestamptz,uuid,bigint,date,text,timestamptz);
            DROP FUNCTION public.billing_lookup_orders(uuid,uuid,text,text,timestamptz,uuid,bigint,date,text,timestamptz);
            DROP FUNCTION public.billing_lookup_shop_eligible(uuid,uuid,uuid,text);
            DROP TABLE public.reopening_owner_consents;
            DROP VIEW public.billing_lookup_shop_labels;
            DROP INDEX public.billing_account_name_seek, public.checkout_order_history_seek, public.checkout_order_amount_seek;
            """);
        foreach (var table in ProviderTables)
        {
            migrationBuilder.Sql($"DROP POLICY billing_lookup_owner_read ON public.{table};");
        }
        foreach (var (table, _) in ReferenceTables)
        {
            migrationBuilder.Sql($"""
                DROP TRIGGER retain_business_reference ON public.{table};
                ALTER TABLE public.{table} DROP COLUMN business_reference;
                """);
        }
        migrationBuilder.Sql("DROP FUNCTION public.random_billing_reference(text);");
    }
#pragma warning restore CA1062
}
