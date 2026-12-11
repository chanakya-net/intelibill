# intelibill — Agent Guide

`CLAUDE.md` and `GEMINI.md` are committed symlinks to this file. Keep it, and every file under `.agents/rules/`, under 12,000 characters (Antigravity's rule-file limit; `scripts/agents/check-agent-rules.sh` enforces it). Keep it to rules that apply across the repository. Anything that belongs to one project goes in that project's docs.

## Start Here: Project Docs

Each project owns its docs. Its `README.md` holds the commands, local setup and the checks a change must pass; its `architecture_doc/` holds the design, invariants and patterns. Before changing a project, read the row for it below. Open another project's docs only when your change crosses into it.

| Working in | Read |
|---|---|
| `src/backend/intelibill/` (merchant API), `tests/backend/intelibill/` | `src/backend/intelibill/README.md`, `src/backend/intelibill/architecture_doc/architecture.md`, `src/backend/intelibill/architecture_doc/patterns.md` |
| `src/backend/licensing/`, `tests/backend/licensing/`, `tests/contracts/licensing/` | `src/backend/licensing/README.md`, `src/backend/licensing/architecture_doc/architecture.md` |
| `src/backend/shared/`, `tests/backend/shared/` | `src/backend/shared/README.md`, `src/backend/shared/architecture_doc/architecture.md` |
| `src/backend/barcode-master-api/`, `tests/backend/barcode-master-api/` | `src/backend/barcode-master-api/AGENTS.md`, `README.md` and `architecture_doc/architecture.md` in that folder |
| `src/backend/hsn-finder-ai/` | `src/backend/hsn-finder-ai/README.md`, `src/backend/hsn-finder-ai/architecture_doc/architecture.md` |
| `src/frontend/intelibill/` (merchant web) | `src/frontend/intelibill/README.md`, `src/frontend/intelibill/architecture_doc/architecture.md`, `src/frontend/intelibill/architecture_doc/patterns.md` |
| `src/frontend/licensing/` (admin web) | `src/frontend/licensing/README.md`, `src/frontend/licensing/architecture_doc/architecture.md` |
| `src/frontend/shared/` (`@intelibill/ui`, `@intelibill/api`) | `src/frontend/shared/README.md`, `src/frontend/shared/architecture_doc/architecture.md` |
| `.tofu/`, `.github/workflows/infra-*.yml` | `.tofu/README.md`, `.tofu/architecture_doc/architecture.md` |

The repo-root `README.md` covers the overview, local setup and the Docker stack. When you change a project's behaviour or structure, update its `README.md` and `architecture_doc/` in the same change. Do not create a root `architecture_doc/`.

`docs/` holds notes that span projects. Read one only when your change touches its subject. Keep them to facts the code cannot state: no migration steps, verification logs or plans.

| Subject | Read |
|---|---|
| Till sessions, expiry-aware selling, sale cancellation, guided onboarding, export limits | `docs/merchant-feature-rules.md` |
| Offline billing: operating policy for shops and support | `docs/operations/offline-sales.md` |
| GST documents the app issues or refuses | `docs/gst-invoice-capability-matrix.md` |
| Licence status, trials, affiliation, entitlement delivery, cancellation, grants, billing, admin recovery | `docs/licensing-feature-rules.md` |
| Running both services together: local stack, signed channels, operator steps | `docs/licensing-rollout.md` |
| Mail and SMS delivery setup | `docs/auth-email-setup.md`, `docs/auth-phone-setup.md` |
| Classifying a table for row-level security | `docs/security/tenant-policy-matrix.md` |
| Why the infrastructure has its shape, and what is deferred | `docs/infrastructure-decisions.md` |

## Toolchain

- **.NET**: SDK pinned in `global.json` (Microsoft Testing Platform runner). Warnings are errors (`Directory.Build.props`), so every build must be analyzer-clean. The backend Dockerfiles pin the SDK and runtime images by digest: move all of them together.
- **NuGet**: Central Package Management. Versions live only in the root `Directory.Packages.props`; `<PackageReference>` is versionless. The supporting services (`barcode-master-api`, `hsn-finder-ai`) disable root CPM with their own `Directory.Build.props` / `Directory.Packages.props`: keep those copies identical and **never** add service packages to the root file.
- **Solutions**: the root `Intelibill.slnx` lists every backend and test project. Each backend also has its own solution; the merchant solution includes HSN, and the licensing solution includes neither supporting service (`ProjectBoundaryAssertions` enforces this).
- **Web**: Bun `1.3.11` only, never `npm` or `yarn`, with a single root `bun.lock`.
- **Database**: PostgreSQL. `docker compose up -d` starts a local one. Integration tests need Docker (Testcontainers).
- **Mobile**: `src/mobile/` is paused and its workflows are off. Do not change it unless asked.

## CI Scope

`.github/workflows/build.yml` builds and tests only the projects a change can affect. `.github/scripts/detect-changed-projects.sh` owns the path-to-project mapping, tested by `.github/scripts/tests/detect-changed-projects.test.sh`. When you add a project, a test root or a shared path, update both and `.github/scripts/tests/workflow-contracts.test.sh`. Barcode, infrastructure and the agent rule files (`.github/workflows/agent-rules.yml`) have their own path-filtered workflows.

## Backend Conventions (Merchant and Licensing)

- Layers: `Domain ← Application ← Infrastructure ← Api`, each registered through its own `DependencyInjection.cs`. Domain holds entities, value objects and domain interfaces; Application holds Wolverine handlers (dispatched from MVC controllers in both APIs) and FluentValidation validators; Infrastructure holds EF Core contexts, repositories and `IEntityTypeConfiguration<T>` mappings; Api holds controllers, endpoints and middleware.
- ErrorOr results for expected failures; FluentValidation for requests.
- Writes go through repository abstractions and `IUnitOfWork`. Map entities with `IEntityTypeConfiguration<T>`, never data annotations.
- The API never applies migrations at startup. Each database starts from one `Baseline` migration: never edit it; add new migrations after it.

## Web Conventions

Angular 22 standalone components, NgRx root and feature stores (merchant web), Spartan primitives through the shared `@intelibill/ui` package, the shared API contract types in `@intelibill/api`, and Transloco i18n. Tests use Vitest (unit) and Playwright (release and UI audits). Do not run the merchant web release audit (`bun run audit:ui:release`) unless explicitly requested.

## Maintainability Rules (All Code)

Every code change follows `.agents/rules/maintainability.md` (rules and a pre-finish checklist). Read it before writing or reviewing code. Tools that support imports load it from the line below. The limits, for tools that do not:

- One statement per line; lines of 140 characters or fewer.
- Methods of 60 lines or fewer (never over 100); source files of 400 lines or fewer; nesting no deeper than three.
- Ten injected dependencies or fewer per class (never over twelve). Every error code defined once, in its catalogue.
- Web: `OnPush`, components of 300 lines or fewer, no bare `.subscribe(`, no unexplained `any`, every string translated.

@.agents/rules/maintainability.md

## Anti-Accretion & Pre-Finish Review (All Code)

Every code change also follows `.agents/rules/review.md` (anti-accretion rules and pre-finish review). Read it before writing or reviewing code. Tools that support imports load it from the line below. The core rules, for tools that do not:

- Ship the smallest clear diff: no intra-layer round-trips, multi-pass build-then-clean loops, speculative flags/engines, or production shims added only for test fixtures. Never code golf; `.agents/rules/maintainability.md` and security/layering invariants always win.
- On any concurrency/locks/RLS/licensing/billing/GST change, or other diffs over ~200 lines or adding helpers/mappings, run a fresh read-only subagent review (when supported) covering premise/failure modes and structural bloat, and report `Residual risk` and `Could not verify` plainly.

@.agents/rules/review.md

## Security Invariants (Merchant and Licensing)

The full rules live in each project's architecture doc. Never weaken these:

- **Row-level security** protects tenant and account data. Session values that policies read are set per statement or per transaction, never left on the connection.
- **Safe logging**: Serilog sinks sit behind `LogEventRedactor` (`Intelibill.Shared.Web`). Never log exception messages, tokens, links or DTOs by hand.
- **Safe errors**: unhandled and API errors answer `{type,title,status,code,traceId,errors?}` through `SafeErrorFactory` and `SafeDiagnosticWriter`. Never return exception text.
