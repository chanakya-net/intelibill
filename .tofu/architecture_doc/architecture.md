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

- Infrastructure changes through a reviewed Dev plan that includes missing database recovery. Application images change only through a release.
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
| Container Apps environment | Merchant API, web app and migration job; HSN finder; Licensing API, Provider Console and migration job. |
| Key Vaults | The Dev vault (signing keys, mail and HSN secrets) and a separate vault for licensing console and Razorpay test secrets. |
| File share | Persistent key storage for the Licensing API, kept across revisions. |
| DNS zone | Optional. Never destroyed by OpenTofu. |

## Surfaces

| Surface | Reachable from |
|---|---|
| Merchant web app, Provider Console | Public HTTPS. Each proxies its API on its own origin. |
| Merchant API, Licensing API, HSN finder | Internal HTTPS inside the environment only. |
| PostgreSQL | TLS, from the exact outbound addresses of the apps and migration jobs that use it. |
| Migration jobs | No ingress; started by hand, normally by a release. |

Dev uses Razorpay Test Mode on the private Licensing API. Its managed identity can read only the named Razorpay
secrets for checkout. The merchant browser opens Razorpay and the Licensing API verifies the payment over outbound
HTTPS. The public apps do not route Razorpay webhooks.

## Identities

| Identity | Trusted from | May |
|---|---|---|
| Plan | Same-repository pull requests and `main` | Read the resource group and the Dev state. Nothing else. |
| Infrastructure apply | The `dev-infra` environment | Manage resources, role assignments and vault keys in the group; write the Dev state. |
| Deploy | The `dev` environment | Update and start only the named apps and migration jobs. |
| Runtime, one per service | The app | Use its own database without owning its tables; read its secrets; sign with its own keys. |
| Migration, one per service | The migration job | Own its database's schema. |
| Database bootstrap | Its manual Container Apps job | Entra administrator on the Dev PostgreSQL server. |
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

## Database

- Infra review compares the two database resources with the live Azure inventory because the general plan skips
  provider refresh. The approval digest includes any missing tracked databases. Apply restores those ARM resources
  using the recorded encoding and collation before applying the saved plan.
- Every approved infrastructure run starts the dedicated database bootstrap job and waits for its execution.
  Its system-assigned identity and the human operator are PostgreSQL Entra administrators. The application release
  identity has no grant on this job. The job uses the version-controlled bootstrap SQL and the four principal IDs.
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
| New Relic | Optional telemetry from the Merchant API, enabled by naming a vault secret. |

## Security invariants

- No workflow identity holds more than its row in [Identities](#identities); none can change the bootstrap root.
- No secret value is in the repository, the state or a workflow log.
- No API is publicly reachable.
- No runtime identity can change a schema, another service's database, or a secret.

## Tests

`tofu test` suites check the Dev root, the egress module and the environment module against fixed inputs, the
firewall rules included. Shell tests cover
the bootstrap roles, the egress discovery and plan guards, and the release and workflow contracts. Every
infrastructure pull request is planned against the real state. Commands are in the
[README](../README.md#local-checks).
