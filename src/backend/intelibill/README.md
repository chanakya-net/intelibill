# Merchant Backend (`Intelibill.Api`)

The merchant API of intelibill: multi-shop inventory, billing, purchasing, credit, tills and offline-sale reconciliation for shop owners and their staff. It serves the merchant web app ([`src/frontend/intelibill`](../../frontend/intelibill/README.md)) and the Android app ([`src/mobile/android/intelibill_mobile`](../../mobile/android/intelibill_mobile/README.md)).

## Stack

ASP.NET Core 11 (controllers + SignalR hubs), C# latest, EF Core 11 on PostgreSQL (Npgsql, row-level security), Wolverine 6.66.1 handlers, FluentValidation 12.2, ErrorOr 2.1.1, Serilog. The .NET SDK is pinned in the repo-root `global.json`; package versions live in the repo-root `Directory.Packages.props` (Central Package Management).

EF Core tracing uses `OpenTelemetry.Instrumentation.EntityFrameworkCore` 1.21.0-beta.2, the latest published version at the .NET 11 upgrade. The package has no stable release.

In Azure, Key Vault signs merchant access tokens. The API verifies them locally with versioned RSA public keys. See [JWT verification and rotation](architecture_doc/architecture.md#merchant-jwt-verification).

## Layout

Dependencies flow inward: `Domain ← Application ← Infrastructure ← Api`. Each layer registers itself through its `DependencyInjection.cs`.

| Path | Purpose |
|---|---|
| `Intelibill.Domain/` | Entities, value objects, domain interfaces. No dependencies. |
| `Intelibill.Application/` | Wolverine handlers and FluentValidation validators under `Features/<Area>/`, shared errors in `Common/Errors/Errors.cs`. |
| `Intelibill.Infrastructure/` | EF Core DbContexts, `IEntityTypeConfiguration<T>` mappings, repositories, migrations, options. |
| `Intelibill.Api/` | Controllers, SignalR hubs, middleware, health checks, startup. |
| `Intelibill.slnx` | Solution: the four projects, the shared libraries, the merchant test projects and, in the `hsn-finder-ai` folder, the HSN finder service and its tests (built with that service's own settings). |
| `Dockerfile`, `Dockerfile.migrate` | API image and EF migration-bundle image. |
| `architecture_doc/` | Architecture and pattern docs for this project. |

Shared libraries used by this API live in [`src/backend/shared`](../shared/README.md). Tests live in `tests/backend/intelibill/` (`unit/` and `integration/`).

## Build, run, test

Run from the repository root.

```bash
dotnet build src/backend/intelibill/Intelibill.slnx
dotnet run --project src/backend/intelibill/Intelibill.Api
```

The API listens on `http://localhost:5277` (`Properties/launchSettings.json`). `appsettings.json` holds defaults with blank secrets and connection values. Put local values, including the database connection (`DatabaseOptions` in `Intelibill.Infrastructure/Options/`), in `Intelibill.Api/appsettings.Development.json`, which is gitignored: create it yourself. A local PostgreSQL is available through `docker compose up -d` at the repository root.

```bash
# Unit tests
dotnet test --project tests/backend/intelibill/unit/Intelibill.Domain.Unit.Tests/Intelibill.Domain.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Application.Unit.Tests/Intelibill.Application.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Api.Unit.Tests/Intelibill.Api.Unit.Tests.csproj

# Integration tests (Docker required: Testcontainers PostgreSQL)
scripts/dev/test-integration.sh [-- --filter-class "*..."]
```

The integration script pre-generates the Wolverine handlers, runs the suite on Testcontainers PostgreSQL and removes the generated files afterwards. Run a filtered class first; run the whole suite when shared code (locking, transactions, dependency registration, persistence) changes. Test structure and parallelism are in [Architecture](architecture_doc/architecture.md).

`LicenceActionClassificationTests` checks the [P04 enforcement inventory](../../../tests/backend/intelibill/integration/Intelibill.Integration.Tests/p04-enforcement-inventory.tsv).
Update the inventory when adding or changing classified entry points.

## Migrations

The API never applies migrations at startup. In Dev, the migration job runs
the EF bundle and reconciles the runtime role before starting the new API
revision. See the [Dev release procedure](../../../.tofu/README.md#publish-and-deploy-the-applications).
For local development, run the migration explicitly.

```bash
dotnet ef migrations add <MigrationName> \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api

dotnet ef database update \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api
```

The context starts from one `Baseline` migration that runs an embedded, verified `pg_dump` script (`Migrations/*_Baseline.sql`). Never edit it; add new migrations after it. Its `Down` is unsupported: recreate the database instead of reverting it (see [Migration baselines](architecture_doc/architecture.md#migration-baselines)).

## Conventions

- ErrorOr results, not exceptions, for expected failures; FluentValidation for requests.
- Repository abstractions plus `IUnitOfWork` for writes; no data annotations on entities.
- Warnings are errors: every build must be analyzer-clean.
- Tenant tables are protected by PostgreSQL RLS keyed on `app.current_user_id` and `app.active_shop_id`. Both are set per statement or per transaction and never left on the connection, so the API is also safe behind a transaction-mode pooler.
- Never log exception messages, tokens, links or DTOs by hand; logging goes through `LogEventRedactor`.
- Auth uses verified email or phone credentials only, with no external identity provider. Every access JWT carries `active_shop_id` and the `AuthSession` id (`sid`); tokens without `sid` are refused. Refresh tokens are single-use SHA-256 hashes chained per session. Roles are `Owner`, `Manager` and `Staff`.
- Rate limiting runs through `RateLimitAttribute` / `RateLimitFilter` over `IAtomicRateLimitStore` (`rate_limit_buckets`). Fail-closed endpoints, including every credential check, answer `503` when the store is down.

## Documentation

- [Architecture](architecture_doc/architecture.md): tenancy, auth and sessions, rate limiting, safe errors, financial operations, stock and purchase receipts, returns, credit, posting periods, offline reconciliation, tills, expiry, test structure, migration baselines.
- [Patterns](architecture_doc/patterns.md): implementation patterns with canonical file references.
- Rollout, setup and operations notes that span projects are in the repo-root [`docs/`](../../../docs).

## HSN lookup

`POST /api/hsn/lookup` takes `{ "productName": "..." }` and returns every HSN code the product is plausibly classified under, each with its GST rate, most likely first:

```json
{ "suggestions": [{ "hsnCode": "10063020", "gstRate": 5 }, { "hsnCode": "10063020", "gstRate": 0 }] }
```

`hsnCode` is 4, 6 or 8 digits and `gstRate` is the total GST rate in percent as a number (`0.25` for 0.25%). A code appears more than once when its rate depends on a condition. `suggestions` is empty when there is no match. `LookupHsnResult` / `HsnSuggestionResult` are the one definition of this shape.

`LookupHsnHandler` answers from the `hsn_cache` table first (`HsnCache.Suggestions`, a `jsonb` column of pairs in order). On a miss `ExternalHsnLookupService` posts to the HSN finder (`HsnService:BaseUrl` + `HsnService:LookupPath`, default `/api/Hsn`) with the shared `X-Api-Key` from `HsnService:ApiKey` and retries timeouts, 429 and 5xx twice. The finder answers with `{hsn_number, gst_rate}` pairs where the rate is text such as `"18%"`; `ExternalHsnSuggestionReader` checks each pair again (4, 6 or 8 ASCII digits; a number from 0 to 100 followed by `%`), drops the ones that fail, removes repeats and turns the rate into a number. The handler caches a non-empty answer. An empty answer is not cached, because the table never expires and the finder also answers with an empty list when the model's reply could not be read. A finder response in any other shape fails the lookup (`hsn.lookup.invalid_response`) and is not cached.

The `HsnCacheSuggestions` migration empties `hsn_cache` when it changes the columns: rows cached as separate code and tax-scenario lists cannot be turned into pairs, and the cache refills on the next lookup.

Docker Compose points the client at `http://hsn-finder:8080`; Azure Dev resolves `HsnService__BaseUrl` and `HsnService__ApiKey` from the Key Vault secrets `hsn-service-base-url` and `hsn-service-api-key`. Deploy the HSN finder before the Merchant API when the pair format changes (the `deploy-dev-apps` action already does). See the [HSN finder README](../hsn-finder-ai/README.md).

## Shop registration directory

The shop create and setup handlers queue name and city snapshots for Licensing. The owner can read delivery status in My Shops. See [registration setup and replay](../../../docs/licensing-rollout.md#shop-registration-directory).

## Shop invitation onboarding

Inviting an email without an existing account provisions a disabled, credential-free pending user row (`users.pending_invitation_email`, gated by `InvitationOnboarding:Enabled`) and links it to the `shop_invitations` row. Public fail-closed rate-limited endpoints (`POST /api/invitations/{id}/onboarding/context` and `POST /api/invitations/{id}/onboarding/complete`) validate the single-use invitation proof, let the recipient set their first password, activate the account, create the shop membership, and issue a session scoped to the inviting shop. Unused pending placeholders are retired after 30 days by `PendingInvitationUserCleanupWorker` while preserving invitation audit history. See [Architecture § Shop Invitation Onboarding](architecture_doc/architecture.md#shop-invitation-onboarding).


## Billing discovery and member names

The merchant API relays account order history, display-name edits and owner-only manager lookup to
Licensing. Manager lookup resolves a single exact verified email or phone, then asks Licensing if
the resulting actor is an active manager of the selected account. The roster reply carries the
shared display name and member reference.

## Merchant order history and reopening

The billing relay exposes signed account-scoped order lookup at `POST /api/billing/accounts/{account}/lookups/orders`. A current shop owner can list closed targets and explicitly issue a named reopening consent for one target under `/api/licensing/shops/{shop}/reopening-requests`.

## Live billing screens

Authenticated clients subscribe to `WatchBilling(accountId)` at `/hubs/billing-updates`. Pass null for the published-plan catalogue before choosing or creating an account. The initial response catches up a new connection. Each later response contains only opaque change stamps. The actor-only stream also carries a membership stamp for the current merchant’s account choices and inbox. Account-scoped streams omit that stamp. Each stamp read is a signed call to Licensing. With `BillingChangeHints:Enabled` (on by default), `BillingChangeHintListener` holds one connection per replica to Licensing (one signed connect, replaced every 4 hours) and a stream rereads only when a `BillingChangeHintV1` names its account or actor, when the catalogue changes, when that connection opens or drops, or every `BillingChangeHints:IdleRecheckSeconds` (300 by default, 900 in Dev). While the connection is down (or when `BillingChangeHints:Enabled` is false), the stream polls every 2 seconds. `EntitlementDelivery:ReconciliationSeconds` (50 to 86400, default 900, 14400 in Dev) sets how often a shop asks Licensing for a fresh snapshot; Licensing still retries undelivered snapshots itself and republishes at licence boundaries and every 47 hours.
