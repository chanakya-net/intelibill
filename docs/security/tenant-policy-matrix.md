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
| `GlobalIdentityData` | Accounts, sessions, credentials, shop identity and delivery outboxes, read with no shop context. | No RLS, no policy: one would break login, shop switching or invitation acceptance. |
| `GlobalReferenceData` | Data shared by every shop. | No RLS, no policy. |

A tenant policy states both `USING` and `WITH CHECK` and compares against
`NULLIF(current_setting('app.active_shop_id', true), '')::uuid`, so an absent context sees and writes nothing
instead of raising a cast error. `FORCE` is needed because the migrator owns the tables.

The GST lookup response captured during first-shop creation lives in `shop_gst_lookup_snapshots` under direct
shop isolation. Its primary key is the shop ID. The record contains the original provider JSON, GSTIN, provider
name and lookup timestamp. Ordinary shop reads only use the reviewed shop profile.

The GST lookup response captured when adding a customer or supplier lives in `party_gst_lookup_snapshots`
under direct shop isolation. Each record belongs to exactly one party through a foreign key that includes
the shop ID. Directory reads use the reviewed party details.

Supplier bill headers and inward GST entries use the direct shop policy. Supplier bill lines and GST expense
details use the parent bill and expense policies. The inward journal also has database triggers that reject
updates, deletes and truncation. Corrections append new facts.

GSTR-2B imports, lines, matches, match cases and case events use the direct shop policy. Composite foreign
keys retain the shop and GST registration across statement, line and case references. The shop policy on
its own does not select a GST registration. Queries and mutation locks also scope by the recipient GSTIN.
Portal lines and case events reject updates, deletes and truncation.

The five GSTR-2B tables use direct shop isolation. Their period and evidence foreign keys also include the
shop and recipient registration. PostgreSQL prevents changing or truncating imported lines and case events.

GSTR-3B adjustments use direct shop isolation and a composite foreign key to the shop's return period.
Reversals reference an adjustment in the same shop and period. The table rejects updates, deletes and truncation.

GSTR-3B adjustments use direct shop isolation. Composite references bind each adjustment to its shop
and return period and bind a reversal to an original in the same scope. The ledger mutation trigger
refuses updates, deletes and truncation.

Tally profiles, ledger mappings, frozen party names, export batches and export items use direct shop isolation.
Party names and export item facts reject updates, deletes and truncation. The batch foreign keys include
the shop so a party or item fact cannot reference another shop's batch. Batch archives are stored in
tenant-scoped file storage (`tally-batches/{shopId:N}/{batchId:N}`) with legacy `bytea` fallback reads;
archives expire after 90 days while the history metadata remains available.

Background export jobs (`export_jobs`) use direct shop isolation (`export_jobs_shop_isolation`), whose read
clause also admits the table owner, as `shop_license_states` does. Two read-only `SECURITY DEFINER` lookups,
`claimable_export_job_shops` and `expired_export_job_shops`, return only the identifiers of shops with due
jobs, refuse callers that carry a shop or user context, and are executable only by the runtime role. Worker
claiming and retention then visit just those shops, one at a time, through `ITenantWriteScope.EnterAsync(shopId)`. During job execution inside a fresh DI scope,
`IWorkerSessionScope` sets both `app.active_shop_id` and `app.current_user_id` (refused whenever an
`HttpContext` is active and single-use per scope), so every query and inner `REPEATABLE READ` snapshot
stays behind row-level security. Export artifacts live in `ITenantFileStore` under
`exports/{shopId:N}/{jobId:N}`, where every read, write and delete validates the shop segment.

GST catalogue preparation tables (`gst_catalogue_scans`, `gst_catalogue_scan_rows`, `gst_catalogue_bulk_applies`)
follow the same pattern under direct shop isolation (`TenantBusinessData`). `gst_catalogue_scans_shop_isolation`
admits the table owner on reads so the read-only `SECURITY DEFINER` lookup `claimable_gst_catalogue_scan_shops`
can return only shop identifiers with queued or lease-expired scans, refusing any caller that carries
`app.active_shop_id` or `app.current_user_id`, executable only by the runtime role. `GstCatalogueScanWorker`
claims and processes one shop at a time under `ITenantWriteScope.EnterAsync(shopId)` and `IWorkerSessionScope`.

Merchant audit outbox rows (`audit_outbox`) use direct shop isolation (`audit_outbox_shop_isolation`, classified
`TenantBusinessData`), with the table-owner read clause so the read-only `SECURITY DEFINER` lookup
`audit_outbox_pending_shops(p_after uuid)` can return pending shop identifiers and oldest timestamps without opening
a transaction for idle shops. The lookup refuses callers carrying `app.active_shop_id` or `app.current_user_id` and
is executable only by the runtime role. Runtime grants explicitly revoke `UPDATE` on `audit_outbox` (and the
runtime role never holds `TRUNCATE`), leaving `SELECT, INSERT, DELETE` so the shipper can drain shipped batches
under `ITenantWriteScope.EnterAsync(shopId)`. Only `AuditOutboxRepository` deletes shipped rows; a source test
enforces that no other code deletes from `audit_outbox`.

Global identity and account audit outbox rows (`identity_audit_outbox`) are classified `GlobalIdentityData` (no RLS,
like `identity_mail` and `identity_sms`) because sign-in, sign-out, credential changes, session revocations, shop
switches, and account-scoped billing downloads run without a single active shop. Runtime grants explicitly revoke
`UPDATE` on `identity_audit_outbox` (and the runtime role never holds `TRUNCATE`), leaving `SELECT, INSERT, DELETE`
so `IdentityAuditShipper` can drain shipped user batches to `audit/accounts/{userId:N}/{yyyy}/{MM}/{dd}.ndjson.gz`.
Only `IdentityAuditOutboxRepository` deletes shipped rows; a source test enforces that no other code deletes from
`identity_audit_outbox`.

## Classify a new table

1. Add one entry to `TenantPolicyManifest.Entries`: `Tenant`, `Child`, signed-service classification,
   or `Exempt` with a written reason.
   `TenantPolicyManifestTests.EveryMappedTable_HasExplicitSecurityClassification` compares the manifest with
   the EF model for exact set equality and fails until the entry exists.
2. For a tenant table, the migration that creates it enables and forces RLS and creates the policy and the
   index. The same test class checks all three.
3. For an exempt table that has a `shop_id` column, also add it to the exclusion lists in
   `scripts/db/verify-tenant-policies.sql` (query 1) and `scripts/db/bootstrap-environment-databases.sql`, or
   those scripts report it as a tenant table with no boundary.

All 139 application tables now have EF mappings. The 28 signed licensing/billing channel tables are
classified `SignedServiceData`: their operation-specific forced-RLS policies are not tenant exemptions.
`SignedServicePolicyManifestTests` pins their exact predicates, command kinds, permissiveness and grants;
migration-owner grants are compared by ownership rather than an environment-specific login name.
`rate_limit_buckets` is an explicitly exempt pre-authentication abuse-protection counter. The distributed
cache and EF migration history remain the only unmapped infrastructure tables.

## Cross-shop access

`ITenantWriteScope.EnterAsync` is the only sanctioned way to touch a tenant table for a shop other than the
request's active one. It lasts for the open transaction only and grants nothing: the caller first establishes
its authority over the target shop (a live membership, a valid invitation, or a shop it just created).

## Where the authority lives

- The manifest states intent. The PostgreSQL catalog states what is enforced, and the tests read it.
- Runtime role and pooled connections: `RestrictedRoleRlsTests`, `PooledConnectionTenantContextTests`.
- A deployed database: run `scripts/db/verify-tenant-policies.sql` after the migration job and before traffic
  shifts (usage is in its header). Empty output is the pass; a row is a finding.

## Licensing plan-switch credits

In the licensing database, `plan_switch_credit_allocations` records how much of a payment confirmation
a later purchase reused. Forced RLS scopes reads to `app.billing_account_id`. An insert requires the
same account and the online attempt or manual receipt of its plan-switch fulfilment. The privileged
provider billing lookup can read allocations while calculating a receipt's refundable balance. Composite foreign
keys tie the fulfilment and funding confirmation to that account. Recorded allocations are immutable.
A shop-status reader sees the predecessor's access cutoff through its existing fulfilment policy.
