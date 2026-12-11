# intelibill — Agent Guide

`CLAUDE.md` and `GEMINI.md` are committed symlinks to this file. Keep it, and every file under `.agents/rules/`, under 12,000 characters (`scripts/agents/check-agent-rules.sh`). Keep it to rules that apply across the repository; project-specific facts live in each project's docs.

## Start Here: Project Docs

Each project owns its `README.md` (commands, local setup, required checks) and `architecture_doc/` (boundaries, invariants, non-obvious traps). Read the row for the project you are changing; open another project's docs only when your change crosses into it.

| Working in | Read |
|---|---|
| `src/backend/intelibill/` (merchant API), `tests/backend/intelibill/` | `src/backend/intelibill/README.md`, `src/backend/intelibill/architecture_doc/architecture.md`, `src/backend/intelibill/architecture_doc/patterns.md` |
| `src/backend/licensing/`, `tests/backend/licensing/`, `tests/contracts/licensing/` | `src/backend/licensing/README.md`, `src/backend/licensing/architecture_doc/architecture.md` |
| `src/backend/shared/`, `tests/backend/shared/` | `src/backend/shared/README.md`, `src/backend/shared/architecture_doc/architecture.md` |
| `src/backend/barcode-master-api/`, `tests/backend/barcode-master-api/` | `src/backend/barcode-master-api/README.md`, `src/backend/barcode-master-api/architecture_doc/architecture.md` |
| `src/backend/hsn-finder-ai/`, `tests/backend/hsn-finder-ai/` | `src/backend/hsn-finder-ai/README.md`, `src/backend/hsn-finder-ai/architecture_doc/architecture.md` |
| `src/frontend/intelibill/` (merchant web) | `src/frontend/intelibill/README.md`, `src/frontend/intelibill/architecture_doc/architecture.md`, `src/frontend/intelibill/architecture_doc/patterns.md` |
| `src/frontend/licensing/` (admin web) | `src/frontend/licensing/README.md`, `src/frontend/licensing/architecture_doc/architecture.md` |
| `src/frontend/shared/` (`@intelibill/ui`, `@intelibill/api`) | `src/frontend/shared/README.md`, `src/frontend/shared/architecture_doc/architecture.md` |
| `.tofu/`, `.github/workflows/infra-*.yml` | `.tofu/README.md`, `.tofu/architecture_doc/architecture.md` |

Code is the source of truth. Update a project's `README.md` only when commands or local setup change, and `architecture_doc/` only when an architectural boundary or invariant changes. Do not create a root `architecture_doc/`. Never hardcode software, framework or library versions, and never duplicate route lists, DTO shapes, config defaults or counts retrievable from code.

`docs/` holds cross-project invariants and operating rules that code alone cannot state (no migration steps, verification logs, PR summaries or plans). Read one only when your change touches its subject:

| Subject | Read |
|---|---|
| Till sessions, expiry-aware selling, sale cancellation, guided onboarding, exports, GST workflows | `docs/merchant-feature-rules.md` |
| Offline billing: operating policy for shops and support | `docs/operations/offline-sales.md` |
| GST documents the app issues or refuses | `docs/gst-invoice-capability-matrix.md` |
| Licence status, trials, affiliation, entitlement delivery, cancellation, grants, billing, admin recovery | `docs/licensing-feature-rules.md` |
| Running both services together: local stack, signed channels, operator steps | `docs/licensing-rollout.md` |
| Mail and SMS delivery setup | `docs/auth-email-setup.md`, `docs/auth-phone-setup.md` |
| Classifying a table for row-level security | `docs/security/tenant-policy-matrix.md` |
| Why the infrastructure has its shape, and what is deferred | `docs/infrastructure-decisions.md` |

## Toolchain

- **.NET**: SDK and `Microsoft.Testing.Platform` runner pinned in `global.json` (pass `--solution` or `--project` to `dotnet test`). Warnings are errors (`Directory.Build.props`). Backend Dockerfiles pin SDK and runtime images by digest: move all of them together.
- **NuGet**: Central Package Management in root `Directory.Packages.props`; `<PackageReference>` is versionless. `barcode-master-api` and `hsn-finder-ai` disable root CPM via their own `Directory.Build.props` / `Directory.Packages.props`: keep their source/test copies identical and never add their packages to the root file.
- **Solutions**: root `Intelibill.slnx` lists every backend and test project. Each backend has its own solution; the merchant solution includes HSN, and the licensing solution includes neither supporting service (`ProjectBoundaryAssertions`).
- **Web**: Bun only (version pinned in root `package.json` `packageManager`), never `npm` or `yarn`, with a single root `bun.lock`.
- **Database**: PostgreSQL (`docker compose up -d` locally). Integration tests require Docker (Testcontainers).
- **Mobile**: `src/mobile/` is paused and scheduled for removal; its workflows are off. Do not touch it.

## CI Scope

`.github/workflows/build.yml` builds and tests only affected projects via `.github/scripts/detect-changed-projects.sh` (tested by `.github/scripts/tests/detect-changed-projects.test.sh`). When adding a project, test root or shared path, update both and `.github/scripts/tests/workflow-contracts.test.sh`. Barcode, infrastructure and agent rules (`.github/workflows/agent-rules.yml`) have separate path-filtered workflows.

## Backend Conventions (Merchant and Licensing)

- Layers: `Domain ← Application ← Infrastructure ← Api`, each wired through its own `DependencyInjection.cs`. Both APIs dispatch Wolverine handlers from MVC controllers, validate requests with FluentValidation, and return `ErrorOr` results for expected failures.
- Writes go through repository abstractions and `IUnitOfWork`. Map entities with `IEntityTypeConfiguration<T>`, never data annotations.
- The API never applies migrations at startup. Each database starts from one immutable `Baseline` migration: never edit it; add new migrations after it.

## Web Conventions

Angular standalone components (package versions in `package.json`), NgRx stores (merchant web), Spartan primitives via `@intelibill/ui`, contract types in `@intelibill/api`, and Transloco i18n. Unit tests use Vitest; UI/release suites use Playwright. Never run `bun run audit:ui:release` unless explicitly requested.

## Rules (All Code)

Read and follow `.agents/rules/maintainability.md` and `.agents/rules/review.md` on every code change:

@.agents/rules/maintainability.md
@.agents/rules/review.md

## Security Invariants (Merchant and Licensing)

- **Row-level security** protects tenant and account data. Session settings read by policies are scoped per statement or transaction, never left on the connection.
- **Safe logging**: Serilog sinks sit behind `LogEventRedactor` (`Intelibill.Shared.Web`). Never log exception messages, tokens, links or DTOs by hand.
- **Safe errors**: unhandled and API errors answer `{type,title,status,code,traceId,errors?}` through `SafeErrorFactory` and `SafeDiagnosticWriter`. Never return exception text.
