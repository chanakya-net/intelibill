# Infrastructure Decisions

Why the Dev infrastructure in `.tofu/` has its present shape: what is chosen, what was rejected, why, and what
should make us revisit it. Commands are in the [runbook](../.tofu/README.md); rules and invariants are in the
[architecture doc](../.tofu/architecture_doc/architecture.md). `dev` is the only Azure environment and holds
synthetic data.

## Tooling

### OpenTofu, one directory per root

- Rejected: Bicep (Azure only), Pulumi (extra runtime), `azd` (limited to its templates), Terraform (BUSL
  licence), `tofu workspace` (the target environment becomes hidden CLI state).
- Why: every change is a plan that is reviewed before it is applied.

## Compute

### Container Apps, Consumption profile, no virtual network

- Rejected: AKS (a cluster to operate for five small apps), Container Instances (no ingress or revisions).
- Why: it runs the repository's images unchanged, with managed HTTPS, internal-only ingress between apps, and
  manual jobs for migrations.
- Revisit: when releases cause visible disruption. Split traffic across revisions then.

### Always on: `min_replicas = 1`, PostgreSQL never stopped

- Rejected: scale to zero with a keep-warm job; stopping PostgreSQL outside working hours.
- Why: Dev metrics showed idle replicas under 0.03 vCPU, so the saving does not pay for cold starts. The
  Licensing API's timers have no inbound request to wake a replica.
- Revisit: when idle compute is a material share of the bill.

### One replica at most: `max_replicas = 1`

- Why: Merchant hubs have no backplane, so a notice reaches only clients of the sending replica
  ([realtime](../src/backend/intelibill/architecture_doc/architecture.md#realtime)). The HSN finder keeps its
  cache and rate-limit counters
  [in process](../src/backend/hsn-finder-ai/architecture_doc/architecture.md#constraints).
- Rejected: Azure SignalR Service or a backplane now. No load justifies the cost and work.
- Revisit: before raising a maximum. Add a backplane, move HSN finder state out of process, and check the
  database connection limit.

### Web apps are Node containers that proxy `/api` and `/hubs`

- Why: the browser uses one origin and no API is public.
- Rejected: Static Web Apps or a CDN (the APIs would need public ingress and CORS); server-side rendering (every
  route is behind sign-in). Revisit rendering when a public, indexable page exists.
- Constraints: Node, not Bun, because WebSocket upgrades through the proxy failed under Bun.
  `Proxy__ForwardLimit` is `2` because ingress and the web proxy are two hops.

## Database

### One server, one database per service

- Rejected: a server per service, at about twice the database cost.
- Accepted: point-in-time restore rewinds both databases, and CPU credits, IO, connections and restarts are
  shared. The grants in [the bootstrap script](../scripts/db/bootstrap-environment-databases.sql) are the only
  boundary, so no workload principal is an administrator and `PUBLIC` cannot connect.
- Size: `B_Standard_B2s`, 32 GB, auto-grow off, 7-day backups, in `indiasouthcentral` while the apps are in
  `centralindia`. Resize only from measured CPU credits, connections and latency. `prevent_destroy` makes a
  region or name change a new server plus a data migration.
- Revisit: before real customer data, or when one service needs a restore the other must not share.

### Entra sign-in only, public endpoint, exact firewall

- Rejected: a password in Key Vault (a secret to rotate and leak); private access (a virtual network and private
  DNS zones cost too much for synthetic data); the "allow Azure services" rule `0.0.0.0` (it admits every Azure
  tenant; the variable validation refuses it).
- Constraints: Entra is the only way in, so the administrator is managed in code and must never be removed.
  PostgreSQL drops packets from other addresses, so a wrong rule shows as a time-out.
- Revisit: before real customer data or a compliance requirement. Move to private access then.

### Runtime and migration identities are separate; migrations run in a job

- Rejected: one principal (the internet-facing identity could alter tables or disable row-level security);
  migrating at API start (replicas race, and a failed migration stops every replica); migrating from a GitHub
  runner (needs a temporary firewall rule for an address outside Azure).
- Constraint: the migrator owns the tables, so tenant tables need `FORCE ROW LEVEL SECURITY`.

### Connection pools of 12 per API replica, no pooler

- Rejected: the Npgsql default of 100 per replica; PgBouncer (nothing at this size needs it).
- Why: both services share one server's connection limit, so excess load must queue in the app. Direct connections also allow server-side prepared statements (`MaxAutoPrepare = 64` per connection, bounded for the shared `B_Standard_B2s` memory budget).
- Revisit: with scale-out. A transaction-mode pooler must leave the Licensing API's `LISTEN` on a direct session connection and either enable prepared-statement support or set `MaxAutoPrepare = 0`.

## Storage

### Private Azure Blob Storage for merchant tenant files, managed-identity only

- Chosen: a `Standard_LRS` `StorageV2` account (`tenant_files_storage_account_name`, defaulting to `intelibilldevfiles`)
  with HTTPS-only (`TLS1_2`), anonymous access off, shared-key access off, and one ARM-managed `tenant-files` container.
  Only the Merchant API managed identity holds container-scoped `Storage Blob Data Contributor`; migrator, web, HSN
  finder, and licensing hold no blob permissions.
- Category-first prefixes (`exports/`, `tally-batches/`, `gstr2b-imports/`) let Azure lifecycle management enforce
  orphan-safe retention without application scans: `delete-expired-exports` removes block blobs after 8 days (7-day app
  retention plus 1-day grace), `delete-expired-tally-batches` removes them after 91 days (90-day retention plus 1-day
  grace), and `gstr2b-imports/` has no auto-delete rule so GST audit uploads stay retained.
- Rejected: storing generated exports or uploaded filings as `bytea` in PostgreSQL (inflates the 32 GB `B_Standard_B2s`
  server and backups); per-tenant containers (control-plane churn); shared keys or SAS tokens (credentials to rotate
  and leak); Azure Files mounts (blob streaming and prefix lifecycle policies fit object storage better).
- Revisit: before real customer data. Add private endpoints on a virtual network, higher redundancy (`ZRS`/`GRS`), and
  blob soft-delete or immutability policies as compliance requires.

### Audit storage: separate account, Hot append blobs, WORM, same region as the apps with sign-in-only access

- Chosen: a separate `StorageV2` account (`audit_storage_account_name`, defaulting to `intelibilldevaudit`; `Standard_LRS`
  in Dev) in `centralindia` beside the apps, with TLS 1.2+, shared-key access off, anonymous blob access off, and
  `publicNetworkAccess = "Enabled"` with no IP rules. Access is enforced solely by Entra ID and two bootstrap custom
  roles: `Intelibill Audit Writer` (blobs/entities `read` and `add/action` only — no `write`, `update/action` or
  `delete`) for the Merchant API identity, and `Intelibill Audit Table Rotator` (`tableServices/tables/read|write|delete`
  Actions only, no data actions) for a dedicated scheduled Container Apps job running a digest-pinned `azure-cli` image.
  No human holds a data role by default.
- Why a separate account: an account containing locked WORM blobs cannot be deleted until retention expires; isolating
  audit storage keeps that constraint off `tenant-files` and separates its RBAC and immutability policies.
- Why Hot append blobs with gzip members: Azure Storage cannot tier append blobs to Cool/Cold (nor can lifecycle rules),
  and write operations cost more than storage at this volume, making Hot append with concatenated gzip members the
  lowest-cost option. Daily `audit{yyyyMMdd}` tables hold a 7-day search copy rotated by the scheduled job (today + 3
  lead days created; tables older than 8 days deleted) so the Merchant API never holds table-delete rights.
- Why same-region sign-in-only access: Azure Storage ignores IP network rules for requests originating from the same
  region, and Container Apps here has no VNet or private endpoint. Keeping the account in `centralindia` avoids
  inter-region transfer fees and matches `tenant-files`.
- Why WORM is unlocked in Dev (1 day) and locked by runbook in production (8 years): GST law (CGST Act s.36) requires
  72 months from the annual return due date (~93 months total), so production uses `audit_retention_days = 2920` with
  `allowProtectedAppendWrites = true`, locked by a manual runbook step after verifying an append and read. Dev stays
  at 1 day unlocked with no `prevent_destroy` so Dev stays rebuildable.
- Rejected: reusing `tenant-files` (couples WORM lifecycle to ephemeral exports); moving the account to
  `postgres_location` to apply IP rules (adds inter-region transfer cost and diverges from `tenant-files`); locking WORM
  from OpenTofu (cannot be undone if misconfigured); a custom .NET rotator project (adds CI scope for two short CLI
  runs a day).
- Revisit: before production, choose `Standard_ZRS` or `Standard_GRS`, set `audit_retention_days = 2920`, add
  `prevent_destroy`, lock the WORM policy via runbook, verify post-expiry lifecycle deletion in Dev, and add private
  endpoints only if Container Apps moves into a virtual network.

## Identity and secrets

### GitHub signs in by OIDC to user-assigned identities split by duty

- Rejected: a service principal secret in GitHub (long-lived, usable by any workflow); app registrations (can be
  given a secret); OpenTofu writing credentials to GitHub (needs an admin token and puts values in state).
- Why: a token for `environment:dev-infra` or `environment:dev` goes only to a job that passed its reviewers.
- Constraints: client IDs are variables, not secrets, so sign-in failures stay readable. Each is named for its
  duty (`AZURE_CLIENT_ID_PLAN`, `_INFRA`, `_DEPLOY`) so a job cannot pick up the wrong one.

### One resource group: broad apply identity, narrow deploy identity

- Chosen: apply holds Contributor, Role Based Access Control Administrator and Key Vault Crypto Officer on the
  group. Deploy holds the custom role `Intelibill Container App Deployer` on each app and job, nothing else.
- Why: creating resources needs write at group scope, and the Dev root creates role assignments and vault keys.
  No built-in role updates an app without also allowing delete or secret listing.
- Accepted: the apply identity can grant itself anything in the group. The controls are the `dev-infra`
  reviewers and the plan digest check, so the deployment workflows and `.tofu/scripts/` are security code.
- Constraints: the deploy role cannot attach identities. If a release needs
  `Microsoft.ManagedIdentity/userAssignedIdentities/assign/action`, grant it on that one identity, never on the
  group. Bootstrap state has its own container because blob roles cannot be scoped below a container.
- Revisit: a production environment gets its own resource group, apply identity and state container.

### Secret values are entered by hand

- Chosen: OpenTofu builds a versionless reference from the vault URI and the secret name, and never reads it.
- Rejected: `random_password` with `azurerm_key_vault_secret`, and `data.azurerm_key_vault_secret`. Both store
  the value in state.
- Accepted: `apply` alone cannot build an environment (see `enable_mail_delivery`, `enable_hsn_finder_secrets`).

### Signing keys are RSA keys that stay in Key Vault (RS256)

- Rejected: a shared HMAC secret. A Standard vault does not generate `oct` keys, and `oct-HSM` needs a Managed HSM.
- Why: the private key cannot be exported, so a compromised API can only request signatures while it has access.
- Accepted: one vault call per token issued. A Key Vault outage stops sign-in and token refresh.
- Constraints: `jwt-signing` rotates by vault policy and tokens validate by `kid`. The five peer signing keys are
  pinned by version with no rotation policy; rotate them in
  [staged order](licensing-rollout.md#signed-channels).

### Key Vault traffic is kept low

- Chosen: Dev replaces signed polling between the APIs with change-driven work (`Notifications__ChangeDriven`,
  `BillingChangeHints__Enabled`, a 4-hour `EntitlementDelivery__ReconciliationSeconds`).
- Why: every signed call between the APIs is one vault signing operation, so a polling interval is a vault
  request rate. Count the vault calls before shortening an interval.

## Delivery

### Images are public GHCR packages, built once and released by digest

- Chosen: **Build** pushes with the job's `GITHUB_TOKEN`; Container Apps pulls anonymously.
- Rejected: Azure Container Registry (a fee and role assignments for nothing needed today); private GHCR (pulls
  need a long-lived token stored as an app secret); rebuilding per release or deploying a tag (base images and
  dependencies move between builds, and a tag can be overwritten).
- Revisit: when images must be private. Add ACR with the admin user off and pull by managed identity.

### Workflow plans run with `-refresh=false` and never write app images

- Why: the plan identity is a Reader, and refreshing Container Apps needs secret listing. State is therefore
  stale after each release, so a plan reads every app's running image from Azure
  (`data.azapi_resource_list.dev_apps`) and plans that value. Migration jobs ignore image changes.
- Rejected: giving the plan identity access to secrets; OpenTofu owning the image (every release becomes an
  apply and waits on the state lock).
- Accepted: drift made outside OpenTofu is invisible to the plan, except what the guards read live: app images
  and revision readiness, mail settings, and firewall addresses. For other drift, run a refreshed plan locally.

## Observability

### No Log Analytics workspace

- Chosen: the live log stream, Azure Monitor metrics, and optional OpenTelemetry export from the Merchant API to
  New Relic when `new_relic_api_key_secret_name` is set.
- Rejected: the New Relic .NET agent. The API already exports OpenTelemetry, so an agent would duplicate it.
- Accepted: the logs of a replica that has gone are not kept. A contract test fails if a log destination is added.

## Cost

No budget or cost alert is defined. The cost levers are the choices above: one database server, no virtual
network, public GHCR, no Log Analytics workspace, and app sizes set from measured use.

## Deferred until production

- **A production environment.** None exists. It needs its own resource group, identities, state and reviewers.
- **Private PostgreSQL access, a server per service, longer backups, a restore drill, high availability.** Each
  adds cost that synthetic data does not justify.
- **Key Vault purge protection.** It cannot be turned off and reserves the vault name for the retention period,
  which blocks rebuilding Dev.
- **Audit WORM lock, `prevent_destroy`, and multi-zone/geo redundancy.** Dev keeps a 1-day unlocked immutability policy
  on `Standard_LRS` so the environment stays rebuildable; production uses 2,920 days (8 years), `prevent_destroy`,
  `Standard_ZRS` or `Standard_GRS`, and locks the WORM policy via the runbook.
- **Custom domains and a DNS zone.** No domain is chosen (`domain_name` is `null`). `App__BaseUrl` (the origin of
  links in mail), `AdminConsole__PublicOrigin` and `ADMIN_PUBLIC_ORIGIN` derive from the Container Apps hostnames
  and change with a domain.
- **More than one replica, retained logs, alerts and budgets.** See the entries above.

## Known limitation

`prevent_destroy` (server, databases, `jwt-signing`, DNS zone) blocks a destroy, not the removal of the resource
from the code. Read every plan for resources to be destroyed.

## Citations in code

Comments under `.tofu/modules/` cite this file by its earlier numbering: `[decision §7]` is
[Secret values are entered by hand](#secret-values-are-entered-by-hand), `[decision §8]` is
[Entra sign-in only, public endpoint, exact firewall](#entra-sign-in-only-public-endpoint-exact-firewall) and
`[decision §18]` is
[Runtime and migration identities are separate](#runtime-and-migration-identities-are-separate-migrations-run-in-a-job).
