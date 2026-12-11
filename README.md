# intelibill

[![Build](https://github.com/chanakya-net/intelibill/actions/workflows/build.yml/badge.svg?branch=main&event=push)](https://github.com/chanakya-net/intelibill/actions/workflows/build.yml)

Inventory management, GST billing, and licensing platform for multi-shop merchants: a merchant API and web app, a licensing service and admin console, and two supporting lookup services.

## Projects

Each project keeps its `README.md` (commands, local setup, required checks) and `architecture_doc/` next to its code.

| Project | Code | Docs |
|---|---|---|
| Merchant API | `src/backend/intelibill` | [README](src/backend/intelibill/README.md), [architecture](src/backend/intelibill/architecture_doc/architecture.md), [patterns](src/backend/intelibill/architecture_doc/patterns.md) |
| Licensing service | `src/backend/licensing` | [README](src/backend/licensing/README.md), [architecture](src/backend/licensing/architecture_doc/architecture.md) |
| Shared backend libraries | `src/backend/shared` | [README](src/backend/shared/README.md), [architecture](src/backend/shared/architecture_doc/architecture.md) |
| Barcode master API | `src/backend/barcode-master-api` | [README](src/backend/barcode-master-api/README.md), [architecture](src/backend/barcode-master-api/architecture_doc/architecture.md) |
| intelliBill GST Info Finder | `src/backend/hsn-finder-ai` | [README](src/backend/hsn-finder-ai/README.md), [architecture](src/backend/hsn-finder-ai/architecture_doc/architecture.md) |
| Merchant web | `src/frontend/intelibill` | [README](src/frontend/intelibill/README.md), [architecture](src/frontend/intelibill/architecture_doc/architecture.md), [patterns](src/frontend/intelibill/architecture_doc/patterns.md) |
| Admin web | `src/frontend/licensing` | [README](src/frontend/licensing/README.md), [architecture](src/frontend/licensing/architecture_doc/architecture.md) |
| Shared web packages (`@intelibill/ui`, `@intelibill/api`) | `src/frontend/shared` | [README](src/frontend/shared/README.md), [architecture](src/frontend/shared/architecture_doc/architecture.md) |
| Infrastructure (OpenTofu on Azure) | `.tofu` | [README](.tofu/README.md), [architecture](.tofu/architecture_doc/architecture.md) |

Tests live under `tests/backend/<project>/` and `tests/contracts/`. Cross-project rules and runbooks live in [docs/](docs). AI coding agent instructions live in [AGENTS.md](AGENTS.md).

## Tech stack

- **Backend**: ASP.NET Core, EF Core on PostgreSQL, Wolverine, FluentValidation, ErrorOr (SDK pinned in `global.json`; package versions in `Directory.Packages.props`).
- **Web**: Angular, NgRx (merchant web), Spartan UI, Tailwind CSS, Transloco (Bun workspace and package versions pinned in `package.json` and root `bun.lock`).
- **Infrastructure**: OpenTofu (`.tofu/.opentofu-version`) on Azure Container Apps, GitHub Actions.

## Getting started

### Prerequisites

- .NET SDK matching `global.json` and `dotnet-ef` CLI matching the EF Core version in `Directory.Packages.props`
- [Bun](https://bun.sh/) matching `packageManager` in root `package.json` (never `npm` or `yarn`)
- Docker (local PostgreSQL, full stack, Testcontainers integration suites) and OpenSSL (full stack certificates/keys)

### One app on the host

```bash
docker compose up -d   # PostgreSQL only, on localhost:5432
```

Follow the project README for the [merchant API](src/backend/intelibill/README.md#build-run-test) or [merchant web](src/frontend/intelibill/README.md#commands).

### Full stack in Docker

```bash
scripts/dev/start-registration-stack.sh                                          # build and start both apps (observe-only default)
INTELIBILL_LICENSING_ENFORCEMENT_ENABLED=true scripts/dev/start-registration-stack.sh up -d   # enable licence enforcement locally
scripts/dev/start-registration-stack.sh prepare-owner owner@example.local ref-1  # bootstrap first Provider Console owner on a fresh DB
scripts/dev/start-registration-stack.sh down                                     # stop and keep data (add -v to wipe both databases)
docker compose --profile full up -d --build frontend                             # merchant API and web only
```

Generated TLS certificates, signed-channel RSA keypairs, and admin MFA/session keys live in gitignored `.env.registration/`. Keep `.env.registration/` as long as you keep the databases; for a clean reset, run `down -v` and delete `.env.registration/` together so `mfa-key.fingerprint` stays aligned (full details in [docs/licensing-rollout.md](docs/licensing-rollout.md)).

| Service | URL |
|---|---|
| Merchant API | `http://127.0.0.1:5277` |
| Merchant web | `http://127.0.0.1:4000` |
| Licensing API | `http://127.0.0.1:5278` |
| Admin web | `http://127.0.0.1:4001` |
| intelliBill GST Info Finder | `http://127.0.0.1:5279` |
| Mail capture (Mailpit) | `http://127.0.0.1:8025` |
| Azurite Blob emulator | `http://127.0.0.1:10000` |
| PostgreSQL | `localhost:5432` |

## Deployment

OpenTofu under [.tofu](.tofu/README.md) defines the Azure Container Apps environment and release workflow; see [.tofu/architecture_doc/architecture.md](.tofu/architecture_doc/architecture.md) and [docs/infrastructure-decisions.md](docs/infrastructure-decisions.md).

## License

GNU Affero General Public License (AGPL-3.0-only). See [LICENSE](LICENSE).
