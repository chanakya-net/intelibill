# Merchant Web

The merchant web app: point of sale, stock, purchasing, customer and supplier accounts, tills, subscription and
offline selling for shop owners and staff. It is a client-rendered Angular PWA (project name `INVENTORY`) that talks
only to the [merchant API](../../backend/intelibill/README.md). Shared UI and API types come from
[`@intelibill/ui` and `@intelibill/api`](../shared/README.md).

- Architecture, state, storage and offline invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md)
- Coding conventions and layout patterns: [architecture_doc/patterns.md](architecture_doc/patterns.md)

## Commands

Run from `src/frontend/intelibill`. Use Bun only (never `npm` or `yarn`); toolchain and library versions are pinned in
the root and app `package.json` (`packageManager`, `engines`, `dependencies`) with the single root `bun.lock`.

```bash
bun install
bun run start                        # dev server, http://localhost:4200
bun run build                        # app, wrapped service worker and server bundle
bun run serve                        # built server, http://localhost:4000
bun run test --watch=false           # all unit specs (Vitest)
bun run test --run <path-fragment>   # some specs
```

CI (`.github/workflows/build.yml`) runs `bun run build` and `bun run test --watch=false --coverage`.

## Configuration

`bun run start` calls the merchant API directly at `http://localhost:5277` (`src/environments/environment.ts`).
A production build uses relative `/api` and `/hubs` paths and needs no rebuild when the API moves.

The built server reads:

| Variable | Default | Purpose |
|---|---|---|
| `API_ORIGIN` | unset | Merchant API origin. `/api` and `/hubs`, WebSocket upgrades included, are proxied to it. Unset, no proxy is mounted. |
| `PORT` | `4000` | Listening port. |
| `WEB_BIND_HOST` | all interfaces | Listening address. |

The proxy keeps the API on the page's origin, so there is no CORS configuration. In the Docker stack the app runs
as `frontend` on `http://127.0.0.1:4000` (`INTELIBILL_WEB_PORT`); see the [root README](../../../README.md).

A local build cannot issue offline sales unless built with `--define IB_OFFLINE_PERMIT_PUBLIC_KEYS=...` pinning the
permit signing key's public half (base64 DER SPKI). See
[offline-permit-finalization-fixture.ts](tests/ui-audit/release/offline-permit-finalization-fixture.ts) for the exact
`--define` format.

## Checks required when you change this app

```bash
# Templates, copy or public/assets/i18n/*.json changed: checks every locale
bun run test --run src/app/core/i18n

# Duplicate styles: never raise scripts/audit-duplicate-styles.ceiling.json; lower it when the count drops
bun run audit:styles:duplicates

# Service worker or build output changed: the production build wraps ngsw-worker.js
bun run build
```

Never ship Angular's bare `ngsw-worker.js`: `bun run build` wraps it with `service-worker/protected-api-worker.js`
so `/api` and `/hubs` always bypass the cache.

When changing theme or palette tokens, shell chrome, or shared UI-kit styles (not routine feature TypeScript edits),
run the scoped palette UI audits (desktop `1440x900` + phone `360x800`; keep `audit:ui:release` opt-in):

```bash
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-matrix'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-adjustments.spec.ts tests/ui-audit/mock/inventory-batches-list.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-state'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/public-pages.spec.ts tests/ui-audit/mock/shell-layout.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-public|@palette-live'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/style-coverage.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-route'
UI_AUDIT_REQUIRE_BASELINE=1 bun x playwright test --config playwright.config.ts tests/ui-audit/login-page.spec.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@ib-default-baseline'
# Same-origin cross-tab palette storage sync (worker fixture builds both apps)
bun x playwright test --config playwright.config.ts --project=chromium-desktop tests/ui-audit/mock/palette-storage-sync.spec.ts
```

## UI audits

Playwright suites under `tests/ui-audit/`. Install the browser once with `bun run audit:ui:setup`.

| Command | Runs |
|---|---|
| `bun run audit:ui:mocked` | Mocked-API screens and print layouts against the dev server. |
| `bun run audit:ui:baseline` | Rewrites the mocked screenshot baselines. Only on purpose. |
| `bun run audit:ui:release` | The production build with service workers on. Build first. Only when explicitly requested. |
| `bun run audit:ui:live` | A smoke run against a real API. Copy `tests/ui-audit/live/live.env.example` first. |
| `bun run audit:ui:onboarding` | Guided onboarding and disconnected receipt parity against a fixture merchant API on its own PostgreSQL. Builds a web bundle with a throwaway permit key. Needs Docker and the .NET SDK. |

Manual local Docker QA guides:

- [Supplier bills and purchase GST](tests/supplier-gst-manual.md)
- [GSTR-2B reconciliation](tests/gstr2b-manual.md)
- [GSTR-3B worksheet](tests/gstr3b-manual.md)
- [TallyPrime export](tests/tally-export-manual.md)
