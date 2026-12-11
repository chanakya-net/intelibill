# InteliBill Licensing API

The provider-side service: administrator identities, billing accounts, the plan catalogue, subscription terms,
payments and the entitlements delivered to the merchant API. It has its own PostgreSQL database and shares no
data with the merchant API.

Design, functional areas and security invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md).
Running it with the merchant API (local stack, ports, signed channels, operator steps):
[docs/licensing-rollout.md](../../../docs/licensing-rollout.md). Feature rules that span both services:
[docs/licensing-feature-rules.md](../../../docs/licensing-feature-rules.md).

## Build, run, test

NuGet vulnerability auditing remains enabled. Infrastructure explicitly references the patched cryptography
package used by IdentityModel; keep its security floor in the root `Directory.Packages.props`. Docker SDK and
runtime digests move together across all backend images.

Run from the repository root.

```bash
dotnet build src/backend/licensing/Intelibill.Licensing.slnx
dotnet run --project src/backend/licensing/Intelibill.Licensing.Api
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Domain.Unit.Tests/Intelibill.Licensing.Domain.Unit.Tests.csproj
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Application.Unit.Tests/Intelibill.Licensing.Application.Unit.Tests.csproj
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Api.Unit.Tests/Intelibill.Licensing.Api.Unit.Tests.csproj
scripts/dev/test-integration.sh --licensing                              # Docker required
.github/scripts/test-licensing-startup-without-handlers.sh                # source-only process startup check
scripts/dev/test-integration.sh --licensing -- --filter-class '*OwnerBootstrapTests'
```

The licensing suite starts the merchant API as well, so the integration script generates the Wolverine handlers of
both APIs ahead of time (cached per API under `.cache/wolverine-codegen/`) and removes them afterwards.
A plain `dotnet test` run compiles the handlers at run time instead (set `INTEGRATION_TEST_PREGENERATED_HANDLERS=1` only
when they were generated). One test runs only there: the API process started in `Production` without generated
handlers, which must exit with nothing but the safe line. Build the test project before a plain `--no-build` run that
follows the script: its output still holds the API the script compiled with generated handlers, which starts.
Outside `Development` (including Production, Staging and Testing), the API loads only pre-generated handlers and refuses to start if one is missing.
The `Dockerfile` generates them. To publish outside Docker, first run
`dotnet run --project src/backend/licensing/Intelibill.Licensing.Api --no-launch-profile -c Release -- codegen write`;
the output (`Intelibill.Licensing.Api/Internal/Generated/`) is gitignored and never committed.

In Development the API serves its OpenAPI document at `/openapi/v1.json` and a Scalar reference at `/scalar/v1`. The
document leaves out the routes other services call with a signed request (`/internal/...` and the payment webhook). No
other environment maps either endpoint. Session-less operations still enforce their own request gates; the reference
says so rather than implying that these operations are unrestricted.

`LicensingLogSafetyTests` exercises both refused calls and successful signed shop registrations and delegated account
reads with tracing enabled and a restricted database role. It checks the actual assertion strings as well as payload
canaries at log sinks, exported spans and in-process activity listeners.

A change must pass the unit tests of every layer it touches and the integration tests for the area it touches. A change to shared database, entitlement or
delegation code must pass the whole suite.

An active paid plan switch quotes the selected monthly or annual price less the unused value of the old term.
Credit is capped at the amount funded by the original purchase, paid capacity increases and any credit carried into the term.
Successful payment starts the selected calendar period. The checkout screen shows the full price, credit and balance due.

## Runtime configuration

`scripts/dev/start-registration-stack.sh` wires all signed channels bidirectionally (`EntitlementDelivery` both ways over internal HTTPS via `server.pfx` and `backend.pfx`, `MerchantBillingDelegation`/`MerchantBillingVerification`, `ShopAffiliationDelivery`, and `ShopTrialDelivery`), enables local catalogue publication (`CataloguePublication__Mode=LocalFixture`, confirmed via live 6-digit login TOTP), passes `Licensing__EnforcementEnabled` (`INTELIBILL_LICENSING_ENFORCEMENT_ENABLED`, default `false`) to the merchant API, and generates `.env.registration/mfa-key` and `.env.registration/session-key`. Exported `INTELIBILL_ADMIN_MFA_LOCAL_KEY` and `INTELIBILL_ADMIN_SESSION_SIGNING_KEY` override those files; the script records the effective MFA key's fingerprint in `.env.registration/mfa-key.fingerprint` and refuses to start on a mismatch to prevent `503 Mfa.KeyUnavailable`. Outside it, configure:

| Section | Purpose |
|---|---|
| `LicensingDatabase` | Runtime database: `Host`, `Database`, `Username`, `Password` locally, `MaxPoolSize` (default `12`), and `MaxAutoPrepare` (default `64`; set `0` behind a transaction-mode pooler without prepared-statement support). On Azure set `UseEntraAuth=true`, no password, and the managed identity's PostgreSQL role as `Username`; `ManagedIdentityClientId` overrides `AZURE_CLIENT_ID`. |
| `AdminConsole` | `PrivateOrigin` (the API ingress) and `PublicOrigin` (the browser-facing console origin). |
| `AdminSessions:SigningKey` | Base64 32-byte key shared by all replicas. Without it, sign-in is unavailable. |
| `AdminMfa` | `ActiveKeyId` and `Keys:<id>`: base64 32-byte roots. Keep every referenced key ID across rotation. Without it, enrollment and sign-in fail closed. |
| `AdminMail` | SMTP for administrator invitations. `LocalCapture=true` (Mailpit) only in Development/Testing. |
| `AdminBootstrap:DataProtectionKeyDirectory` | Shared Data Protection key ring for multiple replicas. |
| `CataloguePublication` | `Mode` (`LocalFixture` in Development/Testing, `Live` elsewhere), `Revision`, `PriceBasis` (`TaxInclusiveFinal`), and `AccountingTreatmentReference`. Publication confirmation requires a live 6-digit TOTP code from the operator's enrolled authenticator. |
| `EntitlementDelivery`, `MerchantBillingVerification`, `ShopAffiliationDelivery`, `ShopTrialDelivery` | Merchant peer origin and signing and verification keys for each signed channel. |
| `Payments` | `Mode` (`Razorpay`, or `LocalSimulator` in Development/Testing), `Profiles`, `ReconcileInBackground`. |
| `Notifications`, `BillingEmail` | Licence notice planning and email delivery. |
| `Reporting:InvoiceIssuanceTarget` | Optional `TimeSpan` for the missing-invoice attention queue. |
| `Observability:Logging` | Optional `MinimumLevel`, `EnablePiiMasking`, `AsyncBufferSize`. Traces have no exporter yet, so there is nothing to configure for them. |

## Migrations

The local stack applies new migrations and runtime grants on every `up`. Every `dotnet ef` command, including
`migrations add`, reads the migrator login from `LicensingMigrationDatabase__*` environment variables. For the
local stack:

```bash
export LicensingMigrationDatabase__Host=localhost \
  LicensingMigrationDatabase__Database=intelibill_licensing_dev \
  LicensingMigrationDatabase__Username=intelibill_licensing_migrator \
  LicensingMigrationDatabase__Password=intelibill_licensing_migrator_password
```

```bash
dotnet ef migrations add <Name> \
  --project src/backend/licensing/Intelibill.Licensing.Infrastructure \
  --startup-project src/backend/licensing/Intelibill.Licensing.Api \
  --context LicensingDbContext
```

## First provider owner

There is no public sign-up. After migration, an operator with the migrator login prepares a one-time,
30-minute setup proof for an independently verified email. The command prints the proof once; deliver it out of
band.

Local stack:

```bash
scripts/dev/start-registration-stack.sh prepare-owner "$VERIFIED_EMAIL" "$ATTESTATION_REFERENCE"
```

Elsewhere, with `LicensingMigrationDatabase__*` set:

```bash
umask 077
dotnet run --project src/backend/licensing/Intelibill.Licensing.Api -- \
  bootstrap-admin prepare --verified-email "$VERIFIED_EMAIL" \
  --verification-reference "$ATTESTATION_REFERENCE" --admin-origin "$ADMIN_ORIGIN" \
  > "$PROTECTED_PROOF_FILE"
```

Then open `/auth/bootstrap` on the admin origin and enter the proof.

For a quick unit run without the explicit timeout probes, pass `--filter-not-trait Category=Timing` to the licensing
Api unit test runner. CI and final verification run those probes too. Bad-input builders discover MVC actions through
their action descriptor, and scenario fixtures fail if any checked-in answer was not replayed by their class.

## PostgreSQL persistence

`LicensingDbContext` registers the shared row-lock command interceptor. Mapped identity and catalogue lock
queries use explicit LINQ lock tags; transaction-local session values and supported advisory acquisitions
use `Intelibill.Shared.Web.Persistence`. Account SMTP pins retain their physical-session lock across the
Sending commit: a transaction-scoped lock cannot replace that boundary. Privileged report functions remain
`SECURITY DEFINER` entry points, not direct table reads.


### Persistence mapping checks

All 147 application tables have EF mappings; the 118 existing SQL-only records exclude their tables
from migrations. The integration suite checks every mapped column and pending-model parity.

`MappedEntitiesMatchPostgreSqlCatalogTests` runs against a migrated PostgreSQL database; no schema
changes or additional packages are required for these mappings.

### Statement-local mapped writes and SQL governance

Plain SQL-only record inserts use an isolated `StatementWriteContext` on the caller's exact connection
and transaction. Each store explicitly adds and saves its own row at the original write site; unrelated
tracked work and audit staging remain on the owner context. PostgreSQL constant defaults are supplied
explicitly where an INSERT-only runtime role cannot read them through `RETURNING`.

`RawSqlJustificationGuardTests` checks every non-migration backend source file in this project for SQL
justifications, dynamic `*Raw*` arguments, and exact per-member invocation counts. The adjacent
`Architecture/raw-sql-sites.txt` is a reviewed ratchet: adding a site or removing a stale entry must be
explicit. Comments prefixed `Pending EF conversion:` identify legacy projections or writes, not approved
PostgreSQL primitives. Existing read-only views are keyless EF mappings, not new database objects.

`LicensingRlsScope` names the existing policy keys through `LicensingSessionSetting`; values, batching and transaction
ownership remain with the operation. Native scalar and void function projections keep the original database entry
points, including their privileged execution boundaries. String-backed JSON projections use the shared JSONB
translation without changing document serialization or adding schema functions.

Registered-shop directory searches normalize names on PostgreSQL and treat `%`, `_` and `\` in a filter as
literal characters. The LIKE expression specifies its backslash escape explicitly.

Boolean function results projected into required consent/approval fields retain their non-nullable contract: an
unexpected SQL NULL fails materialization rather than silently becoming false. WHERE and CASE predicates still
use PostgreSQL's three-valued logic; a NULL predicate does not select a row or choose the true CASE branch.

### CI test scheduling

CI runs this service's integration classes in two dynamic shards with four slots each. The first shard also runs
all licensing unit projects; shared consumer suites ride on only one selected backend. Class filters apply only
to `Intelibill.Licensing.Integration.Tests`, never to unit or shared projects. Assignment uses native xUnit JSON
discovery and balances estimated runnable case counts without maintaining class lists. Discovery failures,
invalid shard indices and empty shards fail the job rather than falling back to an unfiltered or empty run.
The source-only missing-handler startup check runs separately and remains part of the publication gate.
