# Admin Web (Provider Console)

Angular single-page app used by InteliBill provider staff to operate the licensing service: account
access status, restrictions, manual payments and refunds, billing documents, the plan catalogue,
administrator access, device sessions and the identity audit log. The browser title is
"InteliBill Provider Console".

- Angular project name: `ADMIN` (`angular.json`), component prefix `adm`
- Workspace package name: `intelibill-admin` (member of the root Bun workspace, single root `bun.lock`)
- Talks only to the licensing API under `/api/admin/**`

## Stack

| Concern | Choice |
|---|---|
| Framework | Angular 22.3 standalone components, signals, `OnPush`, `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })`, TypeScript 6.0 |
| UI | `@intelibill/ui` (Bazaar Ledger Helm · `IB-Default`, `Indigo Ink`, `Cobalt`, `Graphite`, and `Lagoon` palettes across System, Light, and Dark modes), Spartan/UI (`@spartan-ng/brain` 1.11), `@angular/cdk` 22.3, Tailwind CSS 4.3 via `@tailwindcss/postcss`, `@lucide/angular` 1.84 (PrimeNG, `@primeuix/themes`, and PrimeIcons removed) |
| Shared code | `@intelibill/ui`, `@intelibill/api` (workspace packages, resolved through `tsconfig.json` paths) |
| HTTP / async | Angular `HttpClient` with one functional interceptor, RxJS 7.8 |
| i18n | `@jsverse/transloco` 8.4 (9 locale files in `src/assets/i18n/`) |
| Build | `@angular/build:application` (browser build only) |
| Unit tests | `@angular/build:unit-test` with Vitest 4 and jsdom |
| Release tests | Playwright 1.62 (Chromium) |
| Runtime | `server.mjs` on Node 24 built-ins (`engines.node`: `>=24.0.0 <26`) |
| Package manager | Bun 1.3.11 (`cli.packageManager` is `bun`; never `npm` or `yarn`) |

There is no NgRx store and no service worker in this app.

## Layout

```text
src/frontend/licensing/
├── angular.json            # single project ADMIN, output dist/ADMIN
├── package.json            # scripts and dependencies
├── tsconfig*.json          # strict TS; path aliases to ../shared/ui and ../shared/api
├── .postcssrc.json         # Tailwind PostCSS plugin
├── server.mjs              # production runtime: static files + /api/admin proxy
├── Dockerfile              # two-stage image (Bun build, Node runtime)
├── src/
│   ├── index.html, main.ts, styles.css
│   ├── assets/i18n/        # 9 locale JSON dictionaries
│   └── app/
│       ├── app.ts, app.html, app.config.ts, app.css   # shell, providers, routes
│       ├── console-navigation.ts            # grant-filtered sidebar groups
│       ├── landing-page.component.*         # capability-driven overview
│       ├── core/                            # auth/ (session, refresh), i18n/ (Transloco loader),
│       │                                    # live/ (SignalR feeds), ui/ (Option 2 primitives & shell widgets)
│       └── features/                        # accounts, admin-users, attention, audit, auth,
│                                            # catalogue, coverage-exceptions, documents,
│                                            # notifications, overview, payments, refunds,
│                                            # reports, restrictions, security
└── tests/
    ├── server.test.mjs     # node:test suite for server.mjs
    └── release/            # Playwright suite against the production build
```

## Scripts

Run from `src/frontend/licensing` after `bun install` at the repository root.

| Script | Command | What it does |
|---|---|---|
| `bun run start` | `NODE_NO_WARNINGS=1 ng serve` | Dev server, `development` configuration (source maps, no optimisation). `angular.json` defines no proxy configuration. |
| `bun run build` | `ng build` | Production build (default configuration) into `dist/ADMIN/browser`, hashed output, bundle budgets enforced. |
| `bun run test` | `ng test` | Vitest unit tests (`src/**/*.spec.ts`). Use `bun run test --watch=false` for a single run. |
| `bun run audit:release` | `ng build && bun x playwright test --config tests/release/playwright.release.config.ts` | Builds the admin app, then runs the Playwright release suite against the built files. The same-origin appearance profile case in `admin-landing.spec.ts` also builds Merchant (`../intelibill`) once inside its worker fixture. |

The Merchant palette storage check uses the same appearance profile fixture and opts into building
the Provider Console bundle within its worker.

The runtime server has its own test suite, run from the repository root:

```bash
node --test src/frontend/licensing/tests/server.test.mjs
```

## How it is served

`server.mjs` is the production runtime and uses Node built-ins only, so the image ships no
`node_modules`. It serves the built files, answers client-side routes with `index.html`, and forwards
`/api/admin` and its descendants to the licensing API. Every other path under `/api` or `/hubs`
answers `404`.

| Variable | Default | Meaning |
|---|---|---|
| `PORT` | `4000` | Listening port |
| `API_ORIGIN` | none (required) | Licensing API origin; must be a bare `http(s)` origin without credentials, path or query |
| `ADMIN_PUBLIC_ORIGIN` | unset | Public console HTTPS origin for a private ingress that routes on `Host`, as in Azure Dev |
| `ADMIN_WEB_ROOT` | `./browser` next to `server.mjs` | Directory of built files |

`Dockerfile` (build context is the repository root) installs the root Bun workspace with
`bun install --frozen-lockfile`, runs `bun run build` here, then copies `dist/ADMIN/browser` and
`server.mjs` into a Node 24 runtime stage that removes npm, exposes `4000`, and runs
`node server.mjs` as user `node`.

In the root [`docker-compose.yml`](../../../docker-compose.yml) the app is the `admin-frontend`
service (profile `full`). It is published on `127.0.0.1:${INTELIBILL_ADMIN_WEB_PORT:-4001}` mapped to
container port `4000`, sets `API_ORIGIN=http://licensing-api:8080`, and starts once `licensing-api`
is healthy.

## Tests

- **Unit**: `*.spec.ts` beside the code under `src/app`, run by `bun run test`.
- **Runtime server**: `tests/server.test.mjs` (`node:test`), covering static serving, path
  confinement, the `/api/admin`-only proxy and `API_ORIGIN` validation.
- **Release**: `tests/release/*.spec.ts`, Playwright in Chromium against `dist/ADMIN/browser`, served
  by `tests/release/static-server.ts` with API responses stubbed per test. The same-origin
  appearance test in `tests/release/admin-landing.spec.ts` uses
  `tests/release/appearance-profile.fixture.ts` to build Merchant once and serve both browser
  bundles on one loopback origin via a per-page header; every other release spec serves only
  `dist/ADMIN/browser`. Output goes to `test-results/release`.

## Appearance

Provider Console exposes the shared `@intelibill/ui` appearance picker in both shells:

- **Compact popover**: available in the topbar on public authentication screens (`/auth/sign-in`,
  enrollment, recovery) and inside the authenticated console topbar.
- **Sidebar profile popover & mobile drawer**: on desktop, appearance mode, 5-palette selection,
  language switching, **My sessions**, and **Sign out** live in the bottom sidebar Profile Popover
  (`BrnPopover`), keeping the collapsible sidebar rail focused on navigation. Inside the mobile
  navigation drawer (`< 960 px`), an expanded inline control stays synchronized with the compact
  topbar trigger.
- **Palettes & modes**: choose **IB-Default**, **Indigo Ink**, **Cobalt**, **Graphite**, or
  **Lagoon** independently of **System**, **Light**, and **Dark**. Pressing `Alt+Shift+M` (or using
  the command-palette theme action) cycles brightness mode while keeping the active palette.
- **Profile scope**: appearance settings stay local to the current browser profile (`localStorage`).
  Provider Console stores its palette separately from Merchant (`intelibill.licensing.palette.v1`
  vs. `intelibill.merchant.palette.v1`) alongside the shared mode key (`intelibill.theme.v1`), so both
  apps remember independent palettes even on the same origin. A fresh browser profile starts in
  **IB-Default** following the operating system appearance.
- **Sign-in**: the saved palette and brightness appear from the first frame. Unreadable storage
  uses **IB-Default** and the operating system appearance. A choice still applies on the current
  page if storage rejects the write.

## Option 2 Split Master-Detail workspaces

Provider Console uses a shared Bazaar Ledger Option 2 layout across every operational domain:

- **Command strip & tab purpose**: every page opens with a compact command strip (`adm-workspace-header`)
  and an explanatory page subheading, paired with underline sub-tabs (`adm-workspace-tabs`) whose
  active tab renders a one-line explanatory purpose bar.
- **Split Master-Detail workbenches**: **Accounts & Access Status** (`/accounts`), **Plan Catalogue**
  (`/catalogue`), and **Administrator Access** (`/admin-users`) place a searchable master list on the
  left and a live inspector pane on the right, collapsing cleanly on narrow viewports.
- **Unified navigation & reachability**: every operational route (including Account Timeline,
  Coverage Exceptions & Transfers, Registered Shops, Accounting Invoices, Refunds, Money Report,
  and Administrator Invitations) is reachable from the capability-filtered sidebar, workspace tabs,
  Overview cards, and the `⌘K` command palette. `/admin-users/invite` requires an authenticated
  provider session (`requireAdminSession`), and `/security/recovery` gates its review form behind
  `admin.recovery.review`.

## Documentation

- [Architecture of this app](architecture_doc/architecture.md)
- [Shared web packages (`@intelibill/ui`, `@intelibill/api`)](../shared/architecture_doc/architecture.md)
- [Licensing backend](../../backend/licensing/architecture_doc/architecture.md)
- [Merchant web app](../intelibill/architecture_doc/architecture.md)
- [Local two-service stack, signed channels and operations](../../../docs/licensing-rollout.md)
- [Licensing feature rules](../../../docs/licensing-feature-rules.md)

## Shop registration directory

Operators with the **Registered shops reader** grant can select a shop by name, city and reference at `/registered-shops`. The picker accepts an empty search and paginates longer lists.

Leave the picker open to see newly registered or renamed shops. It keeps the current name filter and refreshes the selected shop after reconnection.

## Selecting billing records

In Manual payments and Billing documents, choose a billing account, then choose one of its orders. The list opens without a search term. An optional filter and **Load more** help with larger accounts. An account or order reference distinguishes otherwise identical choices. A queue link opens the same order directly.

The account-status, restriction, grant, refund and reporting pages use choices scoped to their own permission. For reopening, the shop owner requests reopening from the shop’s subscription status in Intelibill. A Licensing Manager selects that named consent during review.

A linked attention item on account status retries one temporary service outage before offering a manual retry.

Billing operators can leave a lookup, refund intake, finance attention queue or money report open. Changes to committed billing records update the visible results automatically. The current filter and visible page depth are retained.

An open invoice history follows new versions. If another operator replaces the version under review, the editor keeps the entered metadata and file, clears the previous confirmation, and asks for review against the new version. A pending upload retains its original bytes and recovery operation.

The release suite checks the Provider Console overview and populated money report in all five palettes, in light
and dark, at desktop and phone widths. It also checks capability-scoped routes, authentication, an open language
menu and a populated report during palette changes, focus and selection, native select contrast, and secondary-surface labels. See the architecture notes for fixture and
route-audit limits.
