# InteliBill Licensing API

Provider-side licensing and billing service: administrator identities and MFA, billing accounts, shop affiliations, plan catalogue, subscription terms, checkout/payments, and signed entitlement delivery to the merchant API. Runs against its own PostgreSQL database and shares no storage with the merchant API.

- Design, lock orders, Wolverine DI rules, and security invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md)
- Running both services together (local stack, `.env.registration/` keys, signed channels): [docs/licensing-rollout.md](../../../docs/licensing-rollout.md)

## Build, run, test

Run from the repository root:

```bash
dotnet build src/backend/licensing/Intelibill.Licensing.slnx
dotnet run --project src/backend/licensing/Intelibill.Licensing.Api
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Domain.Unit.Tests/Intelibill.Licensing.Domain.Unit.Tests.csproj
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Application.Unit.Tests/Intelibill.Licensing.Application.Unit.Tests.csproj
dotnet test --project tests/backend/licensing/unit/Intelibill.Licensing.Api.Unit.Tests/Intelibill.Licensing.Api.Unit.Tests.csproj
scripts/dev/test-integration.sh --licensing                              # Docker required (starts licensing + merchant hosts)
.github/scripts/test-licensing-startup-without-handlers.sh                # source-only process startup check
scripts/dev/test-integration.sh --licensing -- --filter-class '*OwnerBootstrapTests'
```

- For a fast API unit run skipping explicit timeout probes, pass `--filter-not-trait Category=Timing` to `Intelibill.Licensing.Api.Unit.Tests` (run the full suite before finishing).
- **Wolverine pre-generated handlers & stale `bin/` `--no-build` trap**: outside `Development` (including `Production`, `Staging`, and `Testing`), the API loads only pre-generated handlers (`TypeLoadMode.Static`) and refuses to start if any handler is missing (`Dockerfile` generates them; to publish outside Docker, run `dotnet run --project src/backend/licensing/Intelibill.Licensing.Api --no-launch-profile -c Release -- codegen write` into gitignored `Intelibill.Licensing.Api/Internal/Generated/`). `scripts/dev/test-integration.sh` pre-generates handlers for both APIs under `.cache/wolverine-codegen/` and removes the source files afterwards, whereas plain `dotnet test` compiles handlers at run time (unless `INTEGRATION_TEST_PREGENERATED_HANDLERS=1`) and runs a `Production` missing-handler process exit check. **Rebuild the test project before running `dotnet test --no-build` after the integration script** — otherwise `bin/` still holds the script's generated-handler API assembly, causing the missing-handler check to start instead of exiting.
- OpenAPI (`/openapi/v1.json`) and Scalar (`/scalar/v1`) are mapped in `Development` only and omit `/internal/**` and payment webhook routes.

## Runtime configuration traps

`scripts/dev/start-registration-stack.sh` wires bidirectional signed channels, TLS certs, and `.env.registration/` MFA/session keys automatically ([docs/licensing-rollout.md](../../../docs/licensing-rollout.md)). When configuring manually (see `appsettings.json` and `*Options` classes):

- **Database poolers & Entra auth**: set `LicensingDatabase:MaxAutoPrepare=0` behind a transaction-mode pooler without prepared-statement support (note also that `LISTEN`/`NOTIFY` billing change hints require a session connection). On Azure, set `UseEntraAuth=true` with no password and the managed identity's PostgreSQL role name as `Username` (`ManagedIdentityClientId` overrides `AZURE_CLIENT_ID`).
- **Fail-closed session & MFA keys**: without `AdminSessions:SigningKey` (32-byte base64), sign-in is disabled; without `AdminMfa` (`ActiveKeyId` and `Keys:<id>`, keeping every referenced key ID across rotations), enrollment and sign-in fail closed (`503 Mfa.KeyUnavailable`). Multi-replica deployments must point `AdminBootstrap:DataProtectionKeyDirectory` to a shared key ring.
- **Startup/environment guards**: `AdminMail:LocalCapture=true`, `CataloguePublication:Mode=LocalFixture`, and `Payments:Mode=LocalSimulator` are permitted only in `Development` and `Testing`. Live catalogue publication confirmation requires a live 6-digit TOTP code from the operator's enrolled authenticator.
- **Payment profile traps**: `Payments:Razorpay:Methods` has no default list and must be configured explicitly (`.NET` configuration arrays merge). When bumping `ManualPayments` `ConfigurationVersion`, keep `ReceivingAccountId`, the 32-byte `ReferenceKey`, and the purpose-bound Data Protection key ring stable so prior manual references and operation replays remain verifiable.

## Migrations

The local Docker stack applies migrations and runtime grants on `up`. **Every `dotnet ef` command — including `migrations add` — requires `LicensingMigrationDatabase__*` environment variables**:

```bash
export LicensingMigrationDatabase__Host=localhost \
  LicensingMigrationDatabase__Database=intelibill_licensing_dev \
  LicensingMigrationDatabase__Username=intelibill_licensing_migrator \
  LicensingMigrationDatabase__Password=intelibill_licensing_migrator_password

dotnet ef migrations add <Name> \
  --project src/backend/licensing/Intelibill.Licensing.Infrastructure \
  --startup-project src/backend/licensing/Intelibill.Licensing.Api \
  --context LicensingDbContext
```

## First provider owner

There is no public sign-up. After migration, an operator with the migrator login issues a one-time, 30-minute setup proof for an independently verified email and delivers it out of band to `/auth/bootstrap`:

```bash
# Local registration stack:
scripts/dev/start-registration-stack.sh prepare-owner "$VERIFIED_EMAIL" "$ATTESTATION_REFERENCE"

# Deployed / standalone (with LicensingMigrationDatabase__* set):
umask 077
dotnet run --project src/backend/licensing/Intelibill.Licensing.Api -- \
  bootstrap-admin prepare --verified-email "$VERIFIED_EMAIL" \
  --verification-reference "$ATTESTATION_REFERENCE" --admin-origin "$ADMIN_ORIGIN" \
  > "$PROTECTED_PROOF_FILE"
```
