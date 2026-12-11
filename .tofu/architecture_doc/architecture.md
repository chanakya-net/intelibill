# Dev Infrastructure Architecture

Scope: OpenTofu under `.tofu/` and the workflows applying it. Commands and operator runbooks: [README](../README.md).

## Purpose and roots

`.tofu/` defines `dev`, the single Azure environment (synthetic test data, no production counterpart):

- **Bootstrap root** (`bootstrap/`, operator-applied): resource group, state storage, GitHub federated identities, and custom RBAC role definitions. Stored in its own state container; no workflow identity can read or write bootstrap state.
- **Dev root** (`envs/dev/`, workflow-applied after `dev-infra` approval): PostgreSQL, Key Vaults, storage accounts, workload identities, Container Apps, and jobs.

Boundaries:
- Infrastructure applies never change running app images; app releases never change infrastructure or settings.
- Secret values never enter Git, OpenTofu state, or workflow logs — OpenTofu manages versionless references only, so rotating a secret value needs no `tofu apply`.

## Topology and network surfaces

- **Region split**: PostgreSQL Flexible Server runs in India South Central (Hyderabad), hosting separate databases for merchant and licensing on one server; all other resources run in Central India.
- **Ingress boundaries**: only the merchant web app and Provider Console have public HTTPS ingress, each proxying its API on its own origin. Merchant API, Licensing API, and GST Info Finder use internal-only Container Apps HTTPS. Migration jobs and the scheduled audit table rotator job have no ingress.
- **Database network & auth**: Entra sign-in only (password auth disabled), TLS required, firewall restricted to the exact outbound IPs of the apps and jobs using it.
- **Payments**: Dev uses Razorpay Test Mode verified over outbound HTTPS from the private Licensing API; public apps route no Razorpay webhooks.
- **Audit WORM state quirk**: `envs/dev` uses `azapi_update_resource` for the `audit` container's WORM policy because Azure exposes the `default` policy endpoint even when inactive; removing or moving that resource address forgets it in state without deleting the Azure policy.

## Identities

| Identity | Scope and boundary |
|---|---|
| Plan | Trusted on same-repo PRs and `main`; read-only on resource group and Dev state. |
| Infrastructure apply | Trusted on `dev-infra`; manages resources, role assignments, vault keys, and Dev state. |
| Deploy | Trusted on `dev`; updates and starts only named Container Apps and migration jobs. |
| Runtime (per API) | Connects to its own database under RLS without schema/table ownership; reads only its permitted secrets and signs only with its own vault keys (public halves shared via settings). Merchant API also holds container-scoped `Storage Blob Data Contributor` on `tenant-files` and account-scoped `Intelibill Audit Writer` (append/read only; no delete, overwrite, or update) on audit storage. |
| Migration (per API) | Owns its database schema; runs forward-only migrations and runtime-grant verification before app rollout. |
| Audit table rotator | Holds `Intelibill Audit Table Rotator` (`tableServices/tables/read`, `write`, `delete` control actions only; zero entity or blob data actions). |
| GST Info Finder | Secret-scoped read grants on its configured Key Vault secrets; no database access. |

## Operational invariants

- **Exact reviewed plan (`-refresh=false`)**: the Reader plan identity cannot list Container App secrets required by a full refresh, so workflow plans run `-refresh=false` and read running app images via `data.azapi_resource_list.dev_apps` (drift outside guarded settings needs a local refreshed plan). Apply rejects a changed plan digest, an unready revision, an image drift since plan time, or automatic replacement of the Container Apps environment. `prevent_destroy` blocks `tofu destroy`, not removing a resource block from `.tf`.
- **Verified digests & serialized runs**: releases deploy only image digests recorded by a successful `main` build; infra and app runs for Dev are serialized.
- **Single-replica, always-on (`min_replicas = 1`, `max_replicas = 1`)**: Licensing timers have no inbound request to wake from zero, Merchant SignalR hubs have no backplane, and GST Info Finder keeps cache and rate-limit state in process. Before raising `max_replicas`, add a SignalR backplane, externalize Finder state, and revisit the shared PostgreSQL connection budget (`MaxPoolSize = 12` per API replica, no pooler — a transaction-mode pooler breaks Licensing `LISTEN` unless kept on a direct session connection and requires `MaxAutoPrepare = 0` or pooler prepared-statement support).
- **Node web proxy (not Bun)**: web containers run Node because WebSocket upgrades (`/hubs`, `/api/admin/live`) failed through Bun's proxy; two hops (Container Apps ingress + Node proxy) require `Proxy__ForwardLimit = 2`.
- **Key Vault call budget & rebuildability**: every JWT issuance and signed API-to-API call performs one Key Vault RSA `sign` (count vault calls before shortening reconciliation intervals; rotate the five version-pinned peer keys in staged verifier-before-signer order). Vault purge protection is intentionally disabled in Dev so the environment stays rebuildable.
- **Liveness vs readiness**: APIs report live without PostgreSQL and ready only when connected to PostgreSQL as their restricted runtime identity.
- **Storage isolation**: both `tenant-files` and `audit` storage accounts disable shared keys and anonymous access; no human holds an audit data role by default. Audit storage uses a separate account in `centralindia` (Azure Storage ignores IP rules for same-region non-VNet traffic, so Entra RBAC is the sole boundary) so locking WORM retention in production (2,920 days under CGST s.36, locked manually via runbook, never in OpenTofu; 1 day unlocked in Dev) never constrains `tenant-files`.

## Tests

`tofu test` suites validate `envs/dev`, egress, and environment modules; shell suites test bootstrap roles, egress discovery/plan guards, and workflow delivery contracts ([README](../README.md#local-checks)).
