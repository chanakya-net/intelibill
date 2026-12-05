-- Bootstrap Dev Merchant and Licensing database access for their managed identities.
-- Start on dbname=postgres as the Dev bootstrap job or operator Entra administrator.
-- Read the host and identity object IDs from `tofu -chdir=.tofu/envs/dev output`.
-- Pass -v app_dev_oid=... -v mig_dev_oid=... -v lic_app_dev_oid=... -v lic_mig_dev_oid=... -f this-file.
-- Use object (principal) IDs, not client IDs.
-- After both migration jobs succeed, repeat with -v post_migration=true to reconcile migrated objects.

\set ON_ERROR_STOP on
\timing off
\if :{?post_migration}
\else
  \set post_migration false
\endif

BEGIN;

DO $$ BEGIN
  IF current_database() <> 'postgres' THEN
    RAISE EXCEPTION 'Dev role registration must start in the postgres database';
  END IF;
END $$;

SELECT pg_advisory_xact_lock(hashtext('intelibill.dev.database-roles'));

CREATE TEMP TABLE desired_dev_roles (role_name name PRIMARY KEY, object_id uuid NOT NULL UNIQUE) ON COMMIT DROP;
INSERT INTO desired_dev_roles VALUES
  ('id-app-dev', :'app_dev_oid'),
  ('id-migrator-dev', :'mig_dev_oid'),
  ('id-licensing-app-dev', :'lic_app_dev_oid'),
  ('id-licensing-migrator-dev', :'lic_mig_dev_oid');

-- A PostgreSQL role with a matching name must already have the intended Entra mapping.
SELECT format(
  'SELECT * FROM pg_catalog.pgaadauth_create_principal_with_oid(%L, %L, %L, false, false)',
  role_name, object_id, 'service'
)
FROM desired_dev_roles AS desired
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = desired.role_name)
\gexec

DO $$ BEGIN
  IF EXISTS (
    SELECT FROM desired_dev_roles AS desired
    LEFT JOIN pg_catalog.pgaadauth_list_principals(false) AS principal
      ON principal.rolname = desired.role_name AND principal.objectid = desired.object_id::text
        AND principal.principaltype = 'service' AND principal.isadmin = 0
    LEFT JOIN pg_roles AS db_role ON db_role.rolname = desired.role_name
    WHERE principal.rolname IS NULL OR db_role.oid IS NULL OR NOT db_role.rolcanlogin
      OR db_role.rolsuper OR db_role.rolcreatedb OR db_role.rolcreaterole OR db_role.rolbypassrls OR db_role.rolreplication
      OR EXISTS (SELECT FROM pg_auth_members WHERE member = db_role.oid)
  ) THEN
    RAISE EXCEPTION 'Unexpected Dev managed-identity mapping or role privileges';
  END IF;
  IF NOT EXISTS (
    SELECT FROM pg_database WHERE datname = 'intelibill_licensing_dev'
      AND pg_get_userbyid(datdba) IN (session_user, 'azure_pg_admin', 'id-licensing-migrator-dev')
  ) THEN
    RAISE EXCEPTION 'Missing Dev Licensing database or unexpected database owner';
  END IF;
END $$;

REVOKE CONNECT, TEMPORARY ON DATABASE intelibill_dev FROM PUBLIC;
REVOKE CONNECT, TEMPORARY ON DATABASE intelibill_licensing_dev FROM PUBLIC;
REVOKE ALL ON DATABASE intelibill_dev FROM "id-licensing-app-dev", "id-licensing-migrator-dev";
REVOKE ALL ON DATABASE intelibill_licensing_dev FROM "id-app-dev", "id-migrator-dev";
REVOKE CREATE, TEMPORARY ON DATABASE intelibill_dev FROM "id-app-dev";
REVOKE CREATE, TEMPORARY ON DATABASE intelibill_licensing_dev FROM "id-licensing-app-dev";
GRANT CONNECT ON DATABASE intelibill_dev TO "id-app-dev", "id-migrator-dev";
GRANT CONNECT ON DATABASE intelibill_licensing_dev TO "id-licensing-app-dev", "id-licensing-migrator-dev";
ALTER DATABASE intelibill_licensing_dev OWNER TO "id-licensing-migrator-dev";

DO $$ BEGIN
  IF EXISTS (
    SELECT FROM desired_dev_roles
    CROSS JOIN (VALUES ('intelibill_dev'), ('intelibill_licensing_dev')) AS db(dbname)
    WHERE has_database_privilege(role_name, dbname, 'CONNECT') IS DISTINCT FROM
      ((role_name IN ('id-app-dev', 'id-migrator-dev')) = (dbname = 'intelibill_dev'))
  ) THEN
    RAISE EXCEPTION 'Dev database CONNECT grants do not isolate the two services';
  END IF;
END $$;
COMMIT;

\c intelibill_dev

BEGIN;
REVOKE ALL ON SCHEMA public FROM PUBLIC;

GRANT USAGE          ON SCHEMA public TO "id-app-dev";
GRANT CREATE, USAGE  ON SCHEMA public TO "id-migrator-dev";

-- The migrator owns what it creates. Without default privileges the runtime
-- identity has no access to anything a later migration adds — and it fails
-- late: everything works until the next migration, then permission denied on
-- that table only.
ALTER DEFAULT PRIVILEGES FOR ROLE "id-migrator-dev" IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO "id-app-dev";
ALTER DEFAULT PRIVILEGES FOR ROLE "id-migrator-dev" IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO "id-app-dev";

-- The runtime identity must not be able to turn the tenant boundary off. It
-- owns no table, so ALTER TABLE ... DISABLE ROW LEVEL SECURITY is refused for
-- it; this states the intent so a future ownership change is a visible break.
REVOKE CREATE ON SCHEMA public FROM "id-app-dev";
DO $$ BEGIN
  IF NOT has_schema_privilege('id-app-dev', 'public', 'USAGE')
    OR has_schema_privilege('id-app-dev', 'public', 'CREATE')
    OR NOT has_schema_privilege('id-migrator-dev', 'public', 'CREATE') THEN
    RAISE EXCEPTION 'Unexpected merchant schema privileges';
  END IF;
END $$;
COMMIT;

\echo '== both dev roles need CONNECT. Runtime needs USAGE and no CREATE. =='
SELECT
  has_database_privilege('id-app-dev', 'intelibill_dev', 'CONNECT') AS app_connect,
  has_database_privilege('id-migrator-dev', 'intelibill_dev', 'CONNECT') AS migrator_connect,
  has_schema_privilege('id-app-dev', 'public', 'USAGE') AS app_usage,
  has_schema_privilege('id-app-dev', 'public', 'CREATE') AS app_create,
  has_schema_privilege('id-migrator-dev', 'public', 'CREATE') AS migrator_create;

\echo '== every tenant table must ENABLE and FORCE row level security =='
\echo '== expect zero rows: a row here is a table with no boundary =='
SELECT c.relname, c.relrowsecurity, c.relforcerowsecurity
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public'
  AND c.relkind = 'r'
  AND (EXISTS (
        SELECT 1 FROM pg_attribute a
        WHERE a.attrelid = c.oid AND a.attname = 'shop_id' AND a.attnum > 0 AND NOT a.attisdropped)
       -- The two line tables derive their shop from a parent and carry no
       -- shop_id of their own, so a column test cannot see them. They are the
       -- only tables whose protection is entirely indirect, which makes them
       -- the ones most worth naming.
       OR c.relname IN ('purchase_order_lines', 'purchase_order_receipt_lines'))
  -- Global identity/dispatch tables listed in TenantPolicyManifest.
  AND c.relname NOT IN ('shop_memberships', 'shop_invitations', 'realtime_connection_leases')
  AND NOT (c.relrowsecurity AND c.relforcerowsecurity)
ORDER BY c.relname;

\echo ''
\echo '== canonical *_shop_isolation policies must state USING and WITH CHECK and parse an =='
\echo '== absent shop context safely. Expect zero rows. =='
SELECT c.relname, p.polname,
       pg_get_expr(p.polqual, p.polrelid)      AS using_expr,
       pg_get_expr(p.polwithcheck, p.polrelid) AS check_expr
FROM pg_policy p
JOIN pg_class c ON c.oid = p.polrelid
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public'
  AND p.polname = c.relname || '_shop_isolation'
  AND (p.polqual IS NULL
       OR p.polwithcheck IS NULL
       OR pg_get_expr(p.polqual, p.polrelid)      NOT ILIKE '%nullif%'
       OR pg_get_expr(p.polwithcheck, p.polrelid) NOT ILIKE '%nullif%')
ORDER BY c.relname;

\echo ''
\echo '== the identity tables must stay OUTSIDE row level security: a policy =='
\echo '== on any of them breaks login, shop switching and invitations. =='
\echo '== Expect zero rows. =='
SELECT c.relname
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public'
  AND c.relname IN ('users', 'shops', 'shop_memberships', 'shop_invitations', 'auth_sessions',
                    'refresh_tokens', 'password_reset_tokens', 'phone_challenges',
                    'email_ownership_challenges', 'identity_mail', 'identity_sms',
                    'rate_limit_buckets', 'realtime_connection_leases')
  AND (c.relrowsecurity OR EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid))
ORDER BY c.relname;

\echo ''
\echo '== the runtime identity must be subject to the policies it is bound by =='
\echo '== expect zero rows; RuntimeRoleGuard refuses to start on a row here =='
SELECT rolname, rolsuper, rolbypassrls
FROM pg_roles
WHERE rolname = 'id-app-dev'
  AND (rolsuper OR rolbypassrls);

\c intelibill_licensing_dev

BEGIN;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
ALTER SCHEMA public OWNER TO "id-licensing-migrator-dev";
REVOKE CREATE ON SCHEMA public FROM "id-licensing-app-dev";
GRANT USAGE ON SCHEMA public TO "id-licensing-app-dev";

-- The runtime can use migrated data without owning the schema or its objects.
ALTER DEFAULT PRIVILEGES FOR ROLE "id-licensing-migrator-dev" IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO "id-licensing-app-dev";
ALTER DEFAULT PRIVILEGES FOR ROLE "id-licensing-migrator-dev" IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO "id-licensing-app-dev";
DO $$ BEGIN
  IF NOT has_schema_privilege('id-licensing-app-dev', 'public', 'USAGE')
    OR has_schema_privilege('id-licensing-app-dev', 'public', 'CREATE')
    OR NOT has_schema_privilege('id-licensing-migrator-dev', 'public', 'CREATE') THEN
    RAISE EXCEPTION 'Unexpected licensing schema privileges';
  END IF;
END $$;
COMMIT;

\echo '== Dev database isolation between Merchant and Licensing =='
SELECT role_name,
       has_database_privilege(role_name, 'intelibill_dev', 'CONNECT') AS merchant_connect,
       has_database_privilege(role_name, 'intelibill_licensing_dev', 'CONNECT') AS licensing_connect
FROM (VALUES ('id-app-dev'), ('id-migrator-dev'), ('id-licensing-app-dev'), ('id-licensing-migrator-dev')) AS roles(role_name)
ORDER BY role_name;

\if :post_migration
  \c intelibill_dev
  \set licensing false
  \set runtime id-app-dev
  \set migrator id-migrator-dev
  \set peer_database intelibill_licensing_dev
  \ir post-migration-runtime-grants.sql

  \c intelibill_licensing_dev
  \set licensing true
  \set runtime id-licensing-app-dev
  \set migrator id-licensing-migrator-dev
  \set peer_database intelibill_dev
  \ir post-migration-runtime-grants.sql
\endif

-- ---------------------------------------------------------------------------
-- STILL TO DO, deliberately not scripted here:
--
-- The distributed-cache table (`CreateIfNotExists=false` in production config)
-- must be created by the migrator before the runtime starts. Its schema comes
-- from the caching provider, so it belongs in a reviewed EF migration rather
-- than invented in this file — see Phase 8.
-- ---------------------------------------------------------------------------

-- ---------------------------------------------------------------------------
-- NO LONGER OUTSTANDING: the runtime privilege checks that used to be listed
-- above as still to do are now executed rather than described.
--
-- RestrictedRoleRlsTests proves the application identity is no superuser, holds
-- no BYPASSRLS, owns no tenant table and cannot disable row-level security.
-- PooledConnectionTenantContextTests proves the shop context is set per request
-- and is never carried from one request to the next by a reused connection.
-- RuntimeRoleGuard repeats the role half of that check at startup in every
-- environment, and refuses to serve traffic when it fails.
--
-- See docs/security/tenant-policy-matrix.md.
-- ---------------------------------------------------------------------------
