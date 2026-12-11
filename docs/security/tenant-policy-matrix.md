# Tenant policy classification

Row-level security (RLS) in the merchant database keeps one shop's rows out of another shop's requests. The
table list is `src/backend/intelibill/Intelibill.Infrastructure/Data/TenantPolicyManifest.cs`, not this file.

## What the boundary covers

It catches a query or write that forgets its `shop_id` predicate. It does not protect the identity tables,
which are exempt by decision, or a process that can set its own session context. A superuser or `BYPASSRLS`
role ignores every policy, so `RuntimeRoleGuard` refuses to start on one outside Development. Never resolve a
production error by granting `BYPASSRLS`.

## Classifications

| `TenantSecurityClassification` | Meaning | Required database state |
|---|---|---|
| `TenantBusinessData` | Merchant data with its own `shop_id`. | RLS enabled and forced, one `<table>_shop_isolation` policy, an index led by the predicate column. |
| `TenantChildData` | A child whose policy checks its parent. A child may also carry a shop key for foreign-key consistency. | The same, on the parent key. |
| `GlobalIdentityData` | Accounts, sessions, credentials, shop identity, pre-authentication abuse counters and identity outboxes, read with no shop context. | No RLS, no policy: one would break login, shop switching or invitation acceptance. |
| `GlobalReferenceData` | Data shared by every shop. | No RLS, no policy. |
| `SignedServiceData` | Signed licensing and billing channel tables. | RLS enabled and forced with operation-specific policies; exact predicates, command kinds, permissiveness and owner-matched grants are pinned by `SignedServicePolicyManifestTests`. |

A tenant policy states both `USING` and `WITH CHECK` and compares against
`NULLIF(current_setting('app.active_shop_id', true), '')::uuid`, so an absent context sees and writes nothing
instead of raising a cast error. `FORCE` is needed because the migrator owns the tables.

## Background workers, outboxes and tenant files

- Tenant-scoped work queues (`export_jobs`, `gst_catalogue_scans`, `audit_outbox`) stay `TenantBusinessData` without
  polling every shop: their read policy also admits the table owner so a narrow, read-only `SECURITY DEFINER`
  discovery function (executable only by the runtime role and refusing any caller carrying `app.active_shop_id` or
  `app.current_user_id`) returns only shop IDs with due work.
- Workers then claim and process one shop at a time under `ITenantWriteScope.EnterAsync(shopId)`. For multi-query
  jobs inside a fresh non-HTTP DI scope, `IWorkerSessionScope` sets `app.active_shop_id` and `app.current_user_id`
  (single-use per scope, refused whenever an `HttpContext` is active) so inner `REPEATABLE READ` snapshots remain
  behind RLS.
- Shipped audit outboxes (`audit_outbox` under `TenantBusinessData`; `identity_audit_outbox` under
  `GlobalIdentityData` for account events without an active shop) revoke `UPDATE` from the runtime role (which never
  holds `TRUNCATE`), leaving `SELECT, INSERT, DELETE` restricted to their dedicated shipper repositories.
- Tenant blob storage (`ITenantFileStore`) isolates prefixes by shop segment and validates the shop on every read,
  write and delete.

## Classify a new table

1. Add one entry to `TenantPolicyManifest.Entries`: `Tenant`, `Child`, `SignedService`, or `Exempt` with a written
   reason. `TenantPolicyManifestTests.EveryMappedTable_HasExplicitSecurityClassification` compares the manifest with
   the EF model for exact set equality and fails until the entry exists; distributed cache and EF migration history
   are the only unmapped infrastructure tables.
2. For a tenant table, the migration that creates it enables and forces RLS and creates the policy and the
   index. The same test class checks all three.
3. For an exempt table that has a `shop_id` column, also add it to the exclusion lists in
   `scripts/db/verify-tenant-policies.sql` (query 1) and `scripts/db/bootstrap-environment-databases.sql`, or
   those scripts report it as a tenant table with no boundary.

## Cross-shop access

`ITenantWriteScope.EnterAsync` is the only sanctioned way to touch a tenant table for a shop other than the
request's active one. It lasts for the open transaction only and grants nothing: the caller first establishes
its authority over the target shop (a live membership, a valid invitation, or a shop it just created).

## Where the authority lives

- The manifest states intent. The PostgreSQL catalog states what is enforced, and the tests read it.
- Runtime role and pooled connections: `RestrictedRoleRlsTests`, `PooledConnectionTenantContextTests`.
- A deployed database: run `scripts/db/verify-tenant-policies.sql` after the migration job and before traffic
  shifts (usage is in its header). Empty output is the pass; a row is a finding.
- In the licensing database, account-owned tables force RLS against `app.billing_account_id` with composite account
  foreign keys, while narrow privileged provider lookups read cross-receipt aggregates such as refundable balances.
