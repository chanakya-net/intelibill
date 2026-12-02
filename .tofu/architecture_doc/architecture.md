# Intelibill Dev infrastructure architecture

The active Azure topology has one environment, `dev`. The bootstrap root
manages the Azure resource group and the infrastructure that OpenTofu and
GitHub Actions need. The dev root owns the database, secrets and
workloads in that group.

## State and identities

The state account uses private containers, Entra authentication, blob
versioning and soft delete. `tfstate` holds `bootstrap.tfstate`, which is
operated separately. `tfstate-dev` holds `dev.tfstate`. The CI plan identity
can read the dev container, and the infrastructure apply identity can write
it. Neither receives a blob data role on the bootstrap container.

GitHub federates the read-only plan identity on same-repository pull requests
and the main branch. The infrastructure and image approval jobs federate
through the `dev-infra` and `dev` GitHub environments respectively. Both
approval jobs target the same Dev Azure environment. The infrastructure job
manages resources, RBAC and Key Vault keys in the resource group. The image
deployment identity has resource-scoped grants for the Merchant and Licensing
apps and migration jobs. The infrastructure review runs through the explicit
`apply-dev-infrastructure` dispatch of **Infra and App Deployment** (`deploy-dev.yml`). If a release depends on new infrastructure, operators
complete that dispatch before requesting the application release.

## Dev workloads

| Resource | Configuration |
|---|---|
| PostgreSQL Flexible Server | PostgreSQL 17, B2s, 32 GiB P4 with storage auto-grow off, seven-day backup retention and Entra-only login |
| Databases | `intelibill_dev` and `intelibill_licensing_dev` on the same server, with separate runtime and migration identities for each service |
| Azure Automation | Central India cloud runbook and two daily PostgreSQL compute schedules |
| Key Vault | RBAC, session and interservice signing keys, SMTP credential and mail outbox encryption key |
| Container Apps environment | Consumption, separate Merchant and Licensing web apps, APIs and manual migration jobs, and the HSN finder |
| Ingress | Public HTTPS for the Merchant web app and Provider Console, internal HTTPS for both APIs and the HSN finder |
| Container images | Digest-pinned Merchant (API, web, migration, HSN finder) and Licensing (API, web, migration) artifacts from GHCR |

OpenTofu passes the public half and version of the merchant JWT key into the Merchant API environment.
The API checks enabled versions in Key Vault and can discover rotated keys between infrastructure applies.
The private key stays in the vault for signing.

The API lives on port 8080. The web app proxies `/api` and `/hubs` on the same
origin. API liveness is independent of PostgreSQL. Readiness proves the API can
reach its database as the runtime identity. Application startup runs without
DDL privileges. The migration job uses its own identity and applies schema
changes before the API is deployed.

GitHub Actions records the scanned digests in a manifest on each successful
`main` publish. An application dispatch verifies the source run, commit and
anonymous pulls before requesting Dev deployment approval. The approved Dev job
uses the same digests for the selected stacks. Each migration execution runs
the bundle and checks runtime grants using its own database identity. Both
jobs must succeed before a combined release updates the Licensing API, Merchant
API and their web apps. Image updates leave the existing runtime settings in
place.

Dev infrastructure automation plans from stored state with refresh disabled
because the plan identity has read access without the provider's secret-listing
permission. A read-only ARM query supplies current API and web images to the
plan. The bootstrap image applies to new apps and migration job templates.
Infrastructure plans require each existing app's latest revision to be ready.
During preview and again before apply, the workflow checks revision readiness
and compares the planned images for every changed existing app with Azure.
It also verifies that a name planned for creation remains free. GitHub
serializes infrastructure and application runs for Dev. Schedule direct Azure
updates outside reviewed infrastructure applies so they cannot race the plan.

Dev web and API each scale from zero to one replica on HTTP demand. Each
returns to zero after a 60-minute idle cooldown. The Licensing API is the
exception and keeps one replica: its reminder, entitlement verification and
payment retry timers have no inbound request to wake them. Dev uses built-in Azure
Monitor resource metrics and live Container Apps logs.

The Licensing workloads start on placeholder images. The Console points its
upstream at the internal Licensing API. The Licensing API and migration job
use separate managed identities for PostgreSQL authentication. Database grants,
interservice signing and image publication precede the application release.
The Entra administrator registers the four database identities before migration.
The migration jobs grant access to existing objects as each service's
migrator. An operator can run the bootstrap command with
`-v post_migration=true` to reconcile the same grants manually. Both runtime roles have
read-only EF history. Only the Licensing migrator can access the private finance
sequence directly among the two Licensing identities.

The APIs use each other's internal Container Apps HTTPS endpoints. The
Merchant and Licensing runtime identities sign through separate Key Vault keys
for entitlement transport. Merchant uses additional keys for billing delegation,
affiliation consent and trial consent. Merchant's session signing key has its
own scope. Each receiver reads the peer's public key indexed by version from
its runtime environment at startup.

The public Provider Console sends HTTP and WebSocket requests to the private
Licensing API ingress. Dev supplies the private and public HTTPS origins to
the API and Console so routing uses the private host and browser security uses
the public host.

Provider Console MFA and session signing use two separate secrets in the
Licensing Console vault. The Licensing API identity gets access at the secret
names. ASP.NET Core Data Protection uses a writable Azure Files directory
shared across Licensing API revisions. The Dev environment identity mounts
the dedicated share using SMB OAuth with shared-key access disabled.

Dev supplies the current catalogue approval revision, the reviewed `Trial-v1`
and `Multi-Shop-5` snapshot hashes, and the paid-plan terms and pricing settings
to the Licensing API. The API checks the exact draft ID, terms versions, and
snapshot hash before preparing or confirming publication.

The HSN finder (`envs/dev/hsn-finder.tf`) is an internal app with 0.25 vCPU and 0.5 GiB that scales from zero to one replica. It has no database identity or firewall rule. Its own managed identity reads only its `hsn-ai-endpoint`, `hsn-ai-api-key`, `hsn-ai-model` and `hsn-service-api-key` secrets in the Dev vault. The Merchant API resolves `hsn-service-base-url` as `HsnService__BaseUrl` and `hsn-service-api-key` as `HsnService__ApiKey`, so the URL can change without an infrastructure apply. The image is released with the merchant stack and is updated before the Merchant API.

## Database networking and deployment

The Dev PostgreSQL region is India South Central (Hyderabad). The Dev
resource group and Container Apps region is Central India.

Azure Automation requests a daily compute stop at 1:30 AM IST and start at
10:00 AM IST. Azure completes each request asynchronously. The Automation
account's system-assigned identity can read, start, and stop only the Dev
PostgreSQL server. The runbook uses the Azure control plane over HTTPS and needs
no database login or firewall rule. The bootstrap root defines the custom role
and the Dev root assigns it at the server.

PostgreSQL requires TLS and exact firewall rules sourced from the combined
outbound addresses of the Merchant API, web and migration job and the
Licensing API and migration job. Newly provisioned workloads
begin with placeholder images so Azure can assign addresses for discovery.
The root receives that current set at plan time and can retain exact prior
addresses during a deliberate topology transition. The routine apply workflow
verifies the saved plan and the live inventory. Check the app and database
path before retiring an address.

The Merchant and Licensing databases share the server. Each database admits its
own runtime and migration identities. The bootstrap records their Entra object
IDs, verifies the role mappings, and sets default table and sequence grants for
objects created by each migrator. The Licensing migrator owns the Licensing
database and schema. The API roles have schema usage and data access.

The APIs use email for account enrollment, recovery and invitations. Both
runtime identities resolve the SMTP host, username, password and sender
address through versionless Key Vault references. Licensing's access to the
Dev vault for SMTP is scoped to the four mail secrets. The Merchant runtime
also resolves its separate outbox encryption key there. OpenTofu manages
the reference metadata and non-secret transport settings. The runtime
identity also signs through Key Vault. The migration identity holds database
schema privileges. The runtime identity can use its tables without owning
them or bypassing row-level security.

For setup, redeployment and verification see the [Dev runbook](../README.md).
