# Dev Infrastructure Architecture

Scope: the OpenTofu in `.tofu/` and the workflows that apply it. Commands, GitHub configuration and the release and
first-deployment steps are in the [README](../README.md). What each application needs from its environment is in
its own architecture doc.

## Purpose

`.tofu/` defines `dev`, the only Azure environment. It holds synthetic test data and has no production
counterpart. It owns:

- the Azure resources of the merchant stack (API, web app, HSN finder) and the licensing stack (API, Provider
  Console), their database and their secrets store;
- the identities that run, migrate, deploy and change them, and what each may do;
- the network paths between them.

Boundaries:

- Infrastructure changes only through a reviewed OpenTofu plan. Application images change only through a release.
  Neither changes what the other owns.
- Secret values never pass through the repository, the state or a workflow. The repository holds names and
  references.

## Roots

| Root | Applied by | Owns |
|---|---|---|
| Bootstrap | An operator, rarely | Resource group, state account, GitHub identities and their roles. |
| Dev | The infrastructure workflow, after approval | Everything else in the resource group. |

Each root has its own state container. No workflow identity can read or write the bootstrap state.

## Topology

| Resource | Shape |
|---|---|
| PostgreSQL server | One server for both stacks, one database each. In India South Central (Hyderabad); everything else is in Central India. |
| Container Apps environment | Merchant API, web app, migration job and scheduled audit table rotator job; HSN finder; Licensing API, Provider Console and migration job. |
| Key Vaults | The Dev vault (signing keys, mail and HSN secrets) and a separate vault for licensing console and Razorpay test secrets. |
| Tenant-files blob storage | Private `StorageV2` (`Standard_LRS`) account with an ARM-managed `tenant-files` container (`publicAccess = None`, shared keys off, TLS 1.2+). Lifecycle deletes `exports/` after 8 days and `tally-batches/` after 91 days; `gstr2b-imports/` is retained. |
| Audit storage | Separate `StorageV2` account (`Standard_LRS` in Dev) in Central India with shared keys off, anonymous access off, TLS 1.2+, sign-in-only access, a private `audit` container with WORM retention (`allowProtectedAppendWrites = true`; 1 day unlocked in Dev, 2920 days locked by runbook in production), and daily `audit{yyyyMMdd}` search tables rotated by a scheduled job. |
| File share | Persistent key storage for the Licensing API, kept across revisions. |
| DNS zone | Optional. Never destroyed by OpenTofu. |

The Dev root uses `azapi_update_resource` for the audit container's WORM policy. Azure returns the `default` policy
endpoint even when retention is inactive. If state tracks the policy under the former resource address, OpenTofu
forgets that address without deleting the policy in Azure.

## Surfaces

| Surface | Reachable from |
|---|---|
| Merchant web app, Provider Console | Public HTTPS. Each proxies its API on its own origin. |
| Merchant API, Licensing API, HSN finder | Internal HTTPS inside the environment only. |
| PostgreSQL | TLS, from the exact outbound addresses of the apps and migration jobs that use it. |
| Migration jobs | No ingress; started by hand, normally by a release. |
| Audit table rotator job | No ingress; runs on schedule (`00:15` and `12:15` UTC) on a digest-pinned `azure-cli` image, not released by the deploy workflow. |

Dev uses Razorpay Test Mode on the private Licensing API. Its managed identity can read only the named Razorpay
secrets for checkout. The merchant browser opens Razorpay and the Licensing API verifies the payment over outbound
HTTPS. The public apps do not route Razorpay webhooks.

## Identities

| Identity | Trusted from | May |
|---|---|---|
| Plan | Same-repository pull requests and `main` | Read the resource group and the Dev state. Nothing else. |
| Infrastructure apply | The `dev-infra` environment | Manage resources, role assignments and vault keys in the group; write the Dev state. |
| Deploy | The `dev` environment | Update and start only the named apps and migration jobs. |
| Runtime, one per service | The app | Use its own database without owning its tables; read its secrets; sign with its own keys. The Merchant API identity also holds container-scoped `Storage Blob Data Contributor` on `tenant-files` and account-scoped custom role `Intelibill Audit Writer` (append/read only, no delete/overwrite/update) on the audit storage account. |
| Migration, one per service | The migration job | Own its database's schema. |
| Audit table rotator | The scheduled rotator job | Custom role `Intelibill Audit Table Rotator` on the audit storage account (`tableServices/tables/read`, `write`, `delete` Actions only; no entity or blob data actions). |
| HSN finder | The app | Read its own secrets. No database. |

## Rules

- **The reviewed plan is the applied plan.** Apply refuses a plan whose digest changed, an app whose latest
  revision is not ready or whose image differs from the plan, or a name planned for creation that is now taken.
  Creating or replacing the Container Apps environment is never automatic.
- **Infrastructure does not move images; releases do not move settings.** An infrastructure apply keeps each
  app's running image. A release changes only the image of the apps it names.
- **Images are what the build verified.** A release deploys only digests recorded by a successful `main` build,
  after checking them, and the reviewer approves those digests.
- **Schema changes come from the migrator, before the app.** A release runs a service's migration and checks its
  runtime grants before updating its app. Apps never hold schema privileges. Migrations go forward only.
- **One run at a time.** Infrastructure and release runs for Dev are serialised.
- **Always running.** Every app keeps exactly one replica and never scales to zero. The Licensing API's timers
  depend on it. The database runs continuously.
- **Healthy means reachable.** An API is live without its database, and ready only when it reaches its database
  as its runtime identity.
- **Exact firewall.** The database admits only the current outbound addresses of the apps and jobs that use it.
  During a move, the old addresses stay until the new path is verified.

## Secrets and keys

- An operator enters every secret value. OpenTofu creates only the references, which are versionless so a new
  value needs no apply.
- Signing keys are created in the vault and never leave it. Each identity may sign only with its own keys; peers
  receive the public halves and their versions through their settings.
- Runtime identities read secrets and never write them. The Licensing API reads only the secrets it names; the
  Merchant API reads the Dev vault.
- The GST Info Finder references both GST provider secrets using its managed identity, with a read grant at each
  secret's scope. `GstLookup__Provider` selects one provider. Infra plan and apply use the same selection.

## Database

- One server, one database per service. Entra sign-in only, no passwords, TLS required.
- Each database admits its own runtime and migration identities and refuses the other service's.
- The migrator owns the schema. The runtime role reads and writes data under row-level security, without owning
  tables or bypassing policies, and reads migration history only.

## Integrations

| Peer | Rule |
|---|---|
| GitHub Actions | Federated sign-in only, no stored Azure secrets. Images are pulled anonymously from public GHCR packages. |
| SMTP provider | Both APIs, through vault references. |
| AI provider | HSN finder only. |
| New Relic | Dev Merchant API telemetry uses the `new-relic-api-key` vault secret by default. |

Dev sets the Merchant API service name to `Intelibill.Api.Dev` for dashboard queries and sets the minimum log level
to `Information` to capture successful requests.

## Security invariants

- No workflow identity holds more than its row in [Identities](#identities); none can change the bootstrap root.
- No secret value is in the repository, the state or a workflow log.
- No API is publicly reachable.
- No runtime identity can change a schema, another service's database, or a secret.
- Tenant files sit in a private, shared-key-free blob container accessible only to the Merchant API runtime identity.
- Audit trail data sits in a separate shared-key-free, anonymous-access-free storage account with a WORM-protected `audit` container; the Merchant API holds append/read-only custom data rights (no delete, overwrite or update), the table rotator holds table-lifecycle Actions only (no data actions), and no human holds a data role by default.

## Tests

`tofu test` suites check the Dev root, the egress module and the environment module against fixed inputs, the
firewall rules included. Shell tests cover
the bootstrap roles, the egress discovery and plan guards, and the release and workflow contracts. Every
infrastructure pull request is planned against the real state. Commands are in the
[README](../README.md#local-checks).
