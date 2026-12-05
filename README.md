# intelibill

[![Build](https://github.com/chanakya-net/intelibill/actions/workflows/build.yml/badge.svg?branch=main&event=push)](https://github.com/chanakya-net/intelibill/actions/workflows/build.yml)

AI-powered inventory management and billing for multi-shop merchants: a merchant API and web app, a licensing service with its admin web app, and two supporting lookup services.

## Projects

Each project keeps its `README.md` (commands, local setup, required checks) and `architecture_doc/` next to its code. Start with the one you are working on.

| Project | Code | Docs |
|---|---|---|
| Merchant API | `src/backend/intelibill` | [README](src/backend/intelibill/README.md), [architecture](src/backend/intelibill/architecture_doc/architecture.md), [patterns](src/backend/intelibill/architecture_doc/patterns.md) |
| Licensing service | `src/backend/licensing` | [README](src/backend/licensing/README.md), [architecture](src/backend/licensing/architecture_doc/architecture.md) |
| Shared backend libraries | `src/backend/shared` | [README](src/backend/shared/README.md), [architecture](src/backend/shared/architecture_doc/architecture.md) |
| Barcode master API | `src/backend/barcode-master-api` | [README](src/backend/barcode-master-api/README.md), [architecture](src/backend/barcode-master-api/architecture_doc/architecture.md) |
| HSN finder AI | `src/backend/hsn-finder-ai` | [README](src/backend/hsn-finder-ai/README.md), [architecture](src/backend/hsn-finder-ai/architecture_doc/architecture.md) |
| Merchant web | `src/frontend/intelibill` | [README](src/frontend/intelibill/README.md), [architecture](src/frontend/intelibill/architecture_doc/architecture.md), [patterns](src/frontend/intelibill/architecture_doc/patterns.md) |
| Admin web | `src/frontend/licensing` | [README](src/frontend/licensing/README.md), [architecture](src/frontend/licensing/architecture_doc/architecture.md) |
| Shared web packages (`@intelibill/ui`, `@intelibill/api`) | `src/frontend/shared` | [README](src/frontend/shared/README.md), [architecture](src/frontend/shared/architecture_doc/architecture.md) |
| Infrastructure (OpenTofu on Azure) | `.tofu` | [README](.tofu/README.md), [architecture](.tofu/architecture_doc/architecture.md) |

Tests live under `tests/backend/<project>/` and `tests/contracts/`. Notes that span projects (feature rules, auth setup, operations, security, infrastructure decisions) are in [docs/](docs). Conventions for AI coding agents are in [AGENTS.md](AGENTS.md).

## Tech stack

- **Backend**: ASP.NET Core 11, EF Core on PostgreSQL, Wolverine, FluentValidation, ErrorOr. The SDK is pinned in `global.json`; package versions live in `Directory.Packages.props`.
- **Web**: Angular 22, NgRx (merchant web), Spartan UI, Tailwind CSS 4, Transloco. Bun workspaces with a single root `bun.lock`.
- **Infrastructure**: OpenTofu on Azure Container Apps, GitHub Actions.

## Getting started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) (version pinned in `global.json`)
- EF Core CLI 11, for migrations run from the host: `dotnet tool install --global dotnet-ef --version 11.0.0`
- [Bun](https://bun.sh/) 1.3.11 (never `npm` or `yarn`)
- Docker, for the local database, the full stack and integration tests; OpenSSL for the full stack

### One app on the host

```bash
docker compose up -d   # PostgreSQL only, on localhost:5432
```

Then follow the app's README: the [merchant API](src/backend/intelibill/README.md#build-run-test) (local settings, migrations, `dotnet run` on `http://localhost:5277`) or the [merchant web](src/frontend/intelibill/README.md#commands) (`bun run start` on `http://localhost:4200`).

### Full stack in Docker

```bash
scripts/dev/start-registration-stack.sh        # build and start both apps; rerun after code changes
scripts/dev/start-registration-stack.sh down   # stop and keep the data (add -v to wipe both databases)
docker compose --profile full up -d --build frontend   # merchant API and web only
```

The script wires all four merchant-to-licensing signed channels (`EntitlementDelivery`, `MerchantBillingDelegation`/`MerchantBillingVerification`, `ShopAffiliationDelivery`, `ShopTrialDelivery`; licensing-to-merchant snapshots still require HTTPS on the merchant backend) and keeps the generated TLS certificate, distinct channel RSA keypairs, and admin MFA/session keys in the git-ignored `.env.registration/`. Exported `INTELIBILL_ADMIN_MFA_LOCAL_KEY` and `INTELIBILL_ADMIN_SESSION_SIGNING_KEY` override `.env.registration/mfa-key` and `session-key`; the script guards against `503 Mfa.KeyUnavailable` by matching the effective MFA key's SHA-256 fingerprint against `.env.registration/mfa-key.fingerprint`. Keep `.env.registration/` as long as you keep the databases (details in [docs/licensing-rollout.md](docs/licensing-rollout.md)).

| Service | URL |
|---|---|
| Merchant API | `http://127.0.0.1:5277` |
| Merchant web | `http://127.0.0.1:4000` |
| Licensing API | `http://127.0.0.1:5278` |
| Admin web | `http://127.0.0.1:4001` |
| HSN finder | `http://127.0.0.1:5279` |
| Mail capture (Mailpit) | `http://127.0.0.1:8025` |
| PostgreSQL | `localhost:5432` |

## Deployment

OpenTofu under [.tofu](.tofu/README.md) defines the Azure Container Apps environment and the release procedure; see its [architecture](.tofu/architecture_doc/architecture.md) and the [decisions](docs/infrastructure-decisions.md) behind it.

## License

GNU Affero General Public License v3.0. See [LICENSE](LICENSE).
