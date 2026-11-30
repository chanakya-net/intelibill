-- Connect as each actual Dev API managed identity to its own database with psql -X -w -f this-file.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL statement_timeout = '30s';

SELECT current_database() = 'intelibill_licensing_dev' AS licensing \gset
DO $$
BEGIN
  IF (current_database(), session_user::text) NOT IN (
    ('intelibill_dev', 'id-app-dev'), ('intelibill_licensing_dev', 'id-licensing-app-dev')
  ) OR current_user <> session_user THEN
    RAISE EXCEPTION 'Connect directly as the runtime identity for this Dev database';
  END IF;

  PERFORM migration_id FROM public."__EFMigrationsHistory" LIMIT 1;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'Expected applied EF migrations';
  END IF;
  BEGIN
    DELETE FROM public."__EFMigrationsHistory" WHERE false;
    RAISE EXCEPTION 'Runtime can modify migration history';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;
  BEGIN
    CREATE TABLE public.dev_runtime_ddl_probe (id integer);
    RAISE EXCEPTION 'Runtime can create tables';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;
  BEGIN
    CREATE TEMP TABLE dev_runtime_temp_probe (id integer);
    RAISE EXCEPTION 'Runtime can create temporary tables';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;
END $$;

\if :licensing
DO $$
DECLARE
  account_ids uuid[] := ARRAY[gen_random_uuid(), gen_random_uuid()];
  actor_ids uuid[] := ARRAY[gen_random_uuid(), gen_random_uuid()];
BEGIN
  FOR i IN 1..2 LOOP
    PERFORM set_config('app.billing_account_id', account_ids[i]::text, true);
    PERFORM set_config('app.billing_actor_id', actor_ids[i]::text, true);
    INSERT INTO public.billing_accounts(id, name, created_by_merchant_user_id, creation_key, creation_request_hash, created_at)
    VALUES (account_ids[i], 'Runtime probe', actor_ids[i], gen_random_uuid(), sha256(''), now());
    INSERT INTO public.billing_account_members(id, account_id, merchant_user_id, role, status, revision, created_at)
    VALUES (gen_random_uuid(), account_ids[i], actor_ids[i], 1, 1, 1, now());
  END LOOP;

  FOR i IN 1..2 LOOP
    PERFORM set_config('app.billing_account_id', account_ids[i]::text, true);
    PERFORM set_config('app.billing_actor_id', actor_ids[i]::text, true);
    IF (SELECT array_agg(id) FROM public.billing_accounts WHERE id = ANY(account_ids)) IS DISTINCT FROM ARRAY[account_ids[i]] THEN
      RAISE EXCEPTION 'Account or membership isolation failed for matching context';
    END IF;
    PERFORM set_config('app.billing_actor_id', actor_ids[3-i]::text, true);
    IF EXISTS (SELECT FROM public.billing_accounts WHERE id = ANY(account_ids)) THEN
      RAISE EXCEPTION 'Foreign actor can see a fixture account';
    END IF;
  END LOOP;

  BEGIN
    INSERT INTO public.billing_accounts(id, name, created_by_merchant_user_id, creation_key, creation_request_hash, created_at)
    VALUES (gen_random_uuid(), 'Wrong scope', actor_ids[1], gen_random_uuid(), sha256(''), now());
    RAISE EXCEPTION 'Runtime can create an account outside its scope';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;
  BEGIN
    PERFORM last_value FROM public.billing_finance_cursor_revision_seq;
    RAISE EXCEPTION 'Runtime can read the private finance sequence';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;

  PERFORM set_config('app.billing_account_id', '', true);
  PERFORM set_config('app.billing_actor_id', '', true);
  IF EXISTS (SELECT FROM public.billing_accounts WHERE id = ANY(account_ids)) THEN
    RAISE EXCEPTION 'Missing context exposes a fixture account';
  END IF;
  PERFORM * FROM public.due_entitlement_verification(now()) LIMIT 1;
END $$;
\else
DO $$
DECLARE
  shop_ids uuid[] := ARRAY[gen_random_uuid(), gen_random_uuid()];
  customer_ids uuid[] := ARRAY[gen_random_uuid(), gen_random_uuid()];
BEGIN
  FOR i IN 1..2 LOOP
    INSERT INTO public.shops(id, name, address, city, state, pincode, created_at)
    VALUES (shop_ids[i], 'Runtime probe', 'Probe', 'Probe', 'Probe', '000000', now());
    PERFORM set_config('app.active_shop_id', shop_ids[i]::text, true);
    INSERT INTO public.customers(id, shop_id, name, phone_number, created_at, credit_policy_mode)
    VALUES (customer_ids[i], shop_ids[i], 'Runtime probe', '0000000000', now(), 1);
  END LOOP;

  FOR i IN 1..2 LOOP
    PERFORM set_config('app.active_shop_id', shop_ids[i]::text, true);
    IF (SELECT array_agg(id) FROM public.customers WHERE id = ANY(customer_ids)) IS DISTINCT FROM ARRAY[customer_ids[i]] THEN
      RAISE EXCEPTION 'Shop isolation failed for matching context';
    END IF;
    UPDATE public.customers SET name = 'Own shop' WHERE id = customer_ids[i];
    IF NOT FOUND THEN
      RAISE EXCEPTION 'Runtime cannot update its own customer';
    END IF;
    UPDATE public.customers SET name = 'Foreign shop' WHERE id = customer_ids[3-i];
    IF FOUND THEN
      RAISE EXCEPTION 'Runtime can update a foreign customer';
    END IF;
  END LOOP;
  BEGIN
    INSERT INTO public.customers(id, shop_id, name, phone_number, created_at, credit_policy_mode)
    VALUES (gen_random_uuid(), shop_ids[1], 'Wrong scope', '0000000001', now(), 1);
    RAISE EXCEPTION 'Runtime can insert a customer in a foreign shop';
  EXCEPTION WHEN insufficient_privilege THEN NULL;
  END;
  PERFORM set_config('app.active_shop_id', '', true);
  IF EXISTS (SELECT FROM public.customers WHERE id = ANY(customer_ids)) THEN
    RAISE EXCEPTION 'Missing context exposes a fixture customer';
  END IF;
  PERFORM * FROM public.due_merchant_entitlement_reconciliation(now()) LIMIT 1;
END $$;
\endif
ROLLBACK;
\echo PASS rollback-only runtime checks
