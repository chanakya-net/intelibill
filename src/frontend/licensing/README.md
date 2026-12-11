# Admin Web (Provider Console)

Angular single-page app ("InteliBill Provider Console") used by provider staff to operate the licensing service:
account status, restrictions, manual payments and refunds, billing documents, the plan catalogue, administrator access,
device sessions, and the identity audit log.

- Angular project name: `ADMIN` (`angular.json`), component selector prefix `adm`
- Workspace package name: `intelibill-admin` (root Bun workspace member; single root `bun.lock`)
- Talks only to the licensing API under `/api/admin/**`
- No NgRx store and no service worker
- Toolchain, runtime, and library versions live in the root and app [`package.json`](package.json) (`packageManager`,
  `engines`, `dependencies`; use Bun only, never `npm` or `yarn`)

## Scripts

Run from `src/frontend/licensing` after `bun install` at the repository root.

| Script | Command | What it does |
|---|---|---|
| `bun run start` | `NODE_NO_WARNINGS=1 ng serve` | Dev server (`development` configuration; `angular.json` defines no dev proxy). |
| `bun run build` | `ng build` | Production browser build into `dist/ADMIN/browser` with bundle budgets enforced. |
| `bun run test` | `ng test` | Vitest unit tests (`src/**/*.spec.ts`). Pass `--watch=false` for a single run. |
| `bun run audit:release` | `ng build && bun x playwright test --config tests/release/playwright.release.config.ts` | Builds the admin app and runs the Playwright release suite against `dist/ADMIN/browser`. |

Run the production runtime server suite from the repository root:

```bash
node --test src/frontend/licensing/tests/server.test.mjs
```

## How it is served

`server.mjs` is the production runtime and uses Node built-ins only, so the runtime image ships zero `node_modules`. It
serves built static assets, falls back to `index.html` for extensionless client routes, and proxies `/api/admin` (plus
explicit `/api/admin/live/` WebSocket upgrades) to the licensing API. Every other `/api` or `/hubs` path answers `404`.

| Variable | Default | Meaning |
|---|---|---|
| `PORT` | `4000` | Listening port |
| `API_ORIGIN` | none (required) | Licensing API origin; bare `http(s)` origin without credentials, path, or query |
| `ADMIN_PUBLIC_ORIGIN` | unset | Public console HTTPS origin for private ingresses routing on `Host` (such as Azure Dev) |
| `ADMIN_WEB_ROOT` | `./browser` next to `server.mjs` | Directory of built files |

[`Dockerfile`](Dockerfile) (build context: repository root) runs `bun install --frozen-lockfile` and `bun run build`,
then copies `dist/ADMIN/browser` and `server.mjs` into a clean Node runtime stage (matching `engines.node` in
[`package.json`](package.json)) without `npm` or `node_modules`, running `node server.mjs` on port `4000` as user
`node`.

In the root [`docker-compose.yml`](../../../docker-compose.yml) the app runs as `admin-frontend` (profile `full`) on
`127.0.0.1:${INTELIBILL_ADMIN_WEB_PORT:-4001}` (`API_ORIGIN=http://licensing-api:8080`) once `licensing-api` is healthy.

## Tests

- **Unit**: `src/**/*.spec.ts` beside the code, run via `bun run test --watch=false`.
- **Runtime server**: [`tests/server.test.mjs`](tests/server.test.mjs) (`node:test`), verifying static path confinement,
  `/api/admin` HTTP and `/api/admin/live/` WebSocket proxy allow-lists, and `API_ORIGIN` validation.
- **Release**: `tests/release/*.spec.ts` (Playwright in Chromium against `dist/ADMIN/browser` via
  `tests/release/static-server.ts` with stubbed API responses). Cross-app same-origin appearance isolation in
  `tests/release/admin-landing.spec.ts` (and Merchant's `palette-storage-sync.spec.ts`) uses
  [`tests/release/appearance-profile.fixture.ts`](tests/release/appearance-profile.fixture.ts) to build both apps once
  and route both bundles on a single loopback origin via an `x-intelibill-app` request header.

## Documentation

- [Architecture of this app](architecture_doc/architecture.md)
- [Shared web packages (`@intelibill/ui`, `@intelibill/api`)](../shared/architecture_doc/architecture.md)
- [Licensing backend](../../backend/licensing/architecture_doc/architecture.md)
- [Merchant web app](../intelibill/architecture_doc/architecture.md)
- [Local two-service stack, signed channels and operations](../../../docs/licensing-rollout.md)
- [Licensing feature rules](../../../docs/licensing-feature-rules.md)
