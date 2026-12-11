# Merchant Backend (`Intelibill.Api`)

Multi-shop inventory, GST billing, purchasing, credit, tills, accounting exports, and offline-sale reconciliation API serving the merchant web app ([`src/frontend/intelibill`](../../frontend/intelibill/README.md)).

- Design, lock orders, and invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md)
- Implementation and integration-test patterns: [architecture_doc/patterns.md](architecture_doc/patterns.md)

## Build, run, test

Run from the repository root:

```bash
dotnet build src/backend/intelibill/Intelibill.slnx
dotnet run --project src/backend/intelibill/Intelibill.Api               # http://localhost:5277

dotnet test --project tests/backend/intelibill/unit/Intelibill.Domain.Unit.Tests/Intelibill.Domain.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Application.Unit.Tests/Intelibill.Application.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Api.Unit.Tests/Intelibill.Api.Unit.Tests.csproj
scripts/dev/test-integration.sh                                           # Docker required
scripts/dev/test-integration.sh -- --filter-class '*SalesPostingTests'
```

- **Wolverine pre-generated handlers**: in `Production`, the host loads only pre-generated handlers (`TypeLoadMode.Static`) and refuses to start if any handler is missing. `Dockerfile` generates them at image build time; `scripts/dev/test-integration.sh` caches them under `.cache/wolverine-codegen/` and removes them afterwards. To publish outside Docker, run `dotnet run --project src/backend/intelibill/Intelibill.Api --no-launch-profile -c Release -- codegen write` first (output in `Intelibill.Api/Internal/Generated/` is gitignored and never committed).
- **Licence action classification gate**: when adding, removing, or reclassifying any endpoint or handler, update `tests/backend/intelibill/integration/Intelibill.Integration.Tests/licence-action-classification-inventory.tsv` (`LicenceActionClassificationTests`).
- **Audit table rebuild CLI**: replay immutable WORM Blob archives back into daily Azure Tables with `dotnet run --project src/backend/intelibill/Intelibill.Api -- audit-rebuild-table --from-day yyyy-MM-dd` (optional `--to-day`, `--shop <uuid>`).

## Local configuration traps

Defaults live in `Intelibill.Api/appsettings.json` and the bound `*Options` classes (`ValidateOnStart`). Put local secrets in gitignored `Intelibill.Api/appsettings.Development.json`; the `backend` service in root `docker-compose.yml` is the complete working local reference, and full-stack signed licensing channels are wired by `scripts/dev/start-registration-stack.sh` ([docs/licensing-rollout.md](../../../docs/licensing-rollout.md)).

- **Database role & poolers**: `Database:RequireRestrictedRuntimeRole` refuses a schema-owner login outside `Development`; it defaults to `false` in `Development`, so connect as `intelibill_app` locally whenever testing row-level security. Set `Database:MaxAutoPrepare=0` behind a transaction-mode connection pooler without prepared-statement support.
- **Identity mail & SMS keys**: `Identity:OutboxKey` (base64 32-byte key, shared across email and SMS outboxes) is required whenever `Email:Enabled` or `PhoneAuth:Enabled` is `true` and has no old-key fallback on rotation (drain queued outbox rows before rotating and restarting replicas). `Identity:PhoneCodeKey` (base64 32-byte HMAC key) is not checked at startup and causes `503 Auth.PhoneDeliveryUnavailable` on challenge requests if missing when `PhoneAuth:Enabled` is `true`. Never set `users.is_email_verified` or clear `users.requires_operator_recovery` directly in SQL.
- **Startup refusals outside `Development`/`Testing`**: `Email:LocalCapture=true`, `RateLimiting:RelaxEndpointPolicies=true`, Azurite `FileStorage:ConnectionString` / `FileStorage:CreateContainerIfNotExists=true`, and `Audit:Provider=Disabled` / `Audit:ConnectionString` / `Audit:CreateIfNotExists=true` all abort startup in deployed environments.
- **One-way licence enforcement**: `Licensing:EnforcementEnabled` (default `false`, omitted from `appsettings*.json`) enables enforcement and records `shop_license_states.enforcement_activated_at` once per shop on projection or sweep; turning it off pauses activation of new shops without unlocking already-enforced shops.

## Migrations

The API never runs migrations at startup. `docker compose --profile full up` applies migrations and runtime grants for the local stack. From the host (`DesignTimeDbContextFactory` reads `Database` from `appsettings.Development.json` or `Database__*` env vars):

```bash
dotnet ef migrations add <Name> \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api

dotnet ef database update \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api
```

Deployed environments run migrations from `Dockerfile.migrate` ([Dev release procedure](../../../.tofu/README.md#publish-and-deploy-the-applications)).
