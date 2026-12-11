-- Included by bootstrap-environment-databases.sql after checking all four Entra mappings.
-- Each service commits independently. A missing migration or unsafe ACL prevents its commit.
BEGIN;
SET LOCAL ROLE :"migrator";

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO :"runtime";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO :"runtime";
REVOKE ALL ON public."__EFMigrationsHistory" FROM :"runtime";
GRANT SELECT ON public."__EFMigrationsHistory" TO :"runtime";

\set claim 'public.claim_entitlement_delivery(timestamptz,uuid)'
\set finish 'public.finish_entitlement_delivery(uuid,uuid,timestamptz,boolean,boolean,text)'
\if :licensing
  REVOKE ALL ON SEQUENCE public.billing_finance_cursor_revision_seq FROM :"runtime";
  \set private_sequence 'public.billing_finance_cursor_revision_seq'
  \set audit_outbox_table ''
  \set identity_audit_outbox_table ''
  SELECT ARRAY[
    :'claim', :'finish',
    'public.due_entitlement_verification(timestamptz)',
    'public.due_transfer_applications(timestamptz)',
    'public.due_scheduled_capacity_reductions(timestamptz)',
    'public.receive_gateway_inbox_event(uuid,text,text,text,text,text,text,text,text,bytea,bytea,timestamptz)',
    'public.claim_gateway_inbox_event(timestamptz,uuid)',
    'public.lock_gateway_inbox_event(uuid,uuid,timestamptz)',
    'public.finish_gateway_inbox_event(uuid,uuid,timestamptz,text,text,boolean)',
    'public.claim_refund(timestamptz,uuid)',
    'public.start_refund_send(uuid,timestamptz)',
    'public.finish_refund(uuid,timestamptz,text,text,text)',
    'public.refund_outcome(uuid,uuid)',
    'public.refund_finance_observation(uuid,uuid)',
    'public.recheck_refund(uuid,uuid,timestamptz,text)',
    'public.receive_refund_hint(uuid,text,text,text,text,text,text,text,text,bytea,bytea,timestamptz)',
    'public.claim_pending_payment(timestamptz,uuid)',
    'public.lock_pending_payment(uuid,timestamptz)',
    'public.finish_pending_payment(uuid,timestamptz,boolean)',
    'public.complete_pending_payment()',
    'public.notification_planner_context(uuid)',
    'public.due_notice_email_candidates(timestamptz,timestamptz,integer)',
    'public.due_notification_planning(timestamptz,uuid,integer)',
    'public.account_notification_billing_members(uuid,uuid,integer)',
    'public.billing_money_facts(uuid,uuid,uuid,text,timestamptz,timestamptz,timestamptz)',
    'public.billing_finance_change_revision(uuid,uuid)',
    'public.provider_billing_lookup(uuid,uuid,text,uuid,text,text,text,timestamptz,uuid,bigint,date,text,timestamptz)',
    'public.finance_attention_facts(uuid,uuid,uuid,text,timestamptz,text,interval)',
    'public.access_attention_facts(uuid,uuid,uuid,text,uuid,timestamptz,integer,integer)'
  ] AS routines \gset
\else
  \set private_sequence ''
  \set audit_outbox_table 'public.audit_outbox'
  \set identity_audit_outbox_table 'public.identity_audit_outbox'
  SELECT format('REVOKE UPDATE ON public.audit_outbox FROM %I', :'runtime')
  WHERE to_regclass(nullif(:'audit_outbox_table', '')) IS NOT NULL
  \gexec
  SELECT format('REVOKE UPDATE ON public.identity_audit_outbox FROM %I', :'runtime')
  WHERE to_regclass(nullif(:'identity_audit_outbox_table', '')) IS NOT NULL
  \gexec
  SELECT ARRAY[
    :'claim',
    :'finish',
    'public.due_merchant_entitlement_reconciliation(timestamptz)',
    'public.pending_shop_enforcement_activations()',
    'public.claimable_export_job_shops(timestamptz,uuid)',
    'public.claimable_gst_catalogue_scan_shops(timestamptz,uuid)',
    'public.expired_export_job_shops(timestamptz,uuid)',
    'public.audit_outbox_pending_shops(uuid)'
  ] AS routines \gset
\endif

-- regprocedure resolves the exact overload and raises if it is missing.
SELECT format('GRANT EXECUTE ON FUNCTION %s TO %I', signature::regprocedure, :'runtime')
FROM unnest(:'routines'::text[]) AS signatures(signature)
\gexec

WITH required AS (
  SELECT signature::regprocedure AS routine FROM unnest(:'routines'::text[]) AS signatures(signature)
), private_routines AS (
  SELECT count(*) AS expected,
    count(*) FILTER (WHERE p.proowner = current_user::regrole
      AND has_function_privilege(:'runtime', p.oid, 'EXECUTE')
      AND NOT EXISTS (
        SELECT FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) acl
        WHERE acl.privilege_type = 'EXECUTE' AND acl.grantee NOT IN (p.proowner, :'runtime'::regrole)
      )) AS granted
  FROM required JOIN pg_proc p ON p.oid = required.routine
), public_objects AS (
  SELECT oid, relkind FROM pg_class WHERE relnamespace = 'public'::regnamespace
), runtime AS (
  SELECT * FROM pg_roles WHERE rolname = :'runtime'
), checks AS (
  SELECT private_routines.*,
    NOT EXISTS (
      SELECT FROM public_objects CROSS JOIN unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE']) AS rights(privilege)
      WHERE relkind IN ('r', 'p') AND oid <> 'public."__EFMigrationsHistory"'::regclass
        AND (CASE
            WHEN (oid = to_regclass(nullif(:'audit_outbox_table', ''))
                  OR oid = to_regclass(nullif(:'identity_audit_outbox_table', '')))
              AND privilege = 'UPDATE'
              THEN has_table_privilege(:'runtime', oid, privilege)
            ELSE NOT has_table_privilege(:'runtime', oid, privilege)
          END
          OR has_table_privilege(:'runtime', oid, 'TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'))
    ) AS tables_ok,
    has_table_privilege(:'runtime', 'public."__EFMigrationsHistory"', 'SELECT')
      AND NOT has_table_privilege(:'runtime', 'public."__EFMigrationsHistory"',
        'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
      AND NOT has_any_column_privilege(:'runtime', 'public."__EFMigrationsHistory"', 'INSERT, UPDATE, REFERENCES') AS history_read_only,
    NOT EXISTS (
      SELECT FROM public_objects WHERE relkind = 'S' AND CASE
        WHEN oid = to_regclass(nullif(:'private_sequence', '')) THEN has_sequence_privilege(:'runtime', oid, 'USAGE, SELECT, UPDATE')
        ELSE NOT has_sequence_privilege(:'runtime', oid, 'USAGE') OR NOT has_sequence_privilege(:'runtime', oid, 'SELECT')
          OR has_sequence_privilege(:'runtime', oid, 'UPDATE')
      END
    ) AS sequences_ok,
    rolcanlogin AND NOT (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication)
      AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member = runtime.oid)
      AND NOT EXISTS (SELECT FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass AND refobjid = runtime.oid AND deptype = 'o')
      AND NOT EXISTS (SELECT FROM pg_namespace n WHERE has_schema_privilege(runtime.oid, n.oid, 'CREATE'))
      AND NOT has_database_privilege(runtime.oid, current_database(), 'CREATE, TEMPORARY')
      AND has_schema_privilege(runtime.oid, 'public', 'USAGE')
      AND has_database_privilege(runtime.oid, current_database(), 'CONNECT')
      AND NOT has_database_privilege(runtime.oid, :'peer_database', 'CONNECT') AS restricted_runtime
  FROM private_routines CROSS JOIN runtime
)
SELECT *, expected = granted AND tables_ok AND history_read_only AND sequences_ok AND restricted_runtime AS passed
FROM checks \gset

\echo :runtime private routines granted :granted / :expected tables :tables_ok history :history_read_only
\echo :runtime sequences :sequences_ok role :restricted_runtime
\if :passed
  COMMIT;
\else
  DO $$ BEGIN RAISE EXCEPTION 'Dev runtime grant verification failed'; END $$;
\endif
