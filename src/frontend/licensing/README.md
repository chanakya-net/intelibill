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
| Framework | Angular 21 standalone components, signals, `OnPush` |
| UI | PrimeNG 21 (`@primeuix/themes`), PrimeIcons, Tailwind CSS 4 via `@tailwindcss/postcss` |
| Shared code | `@intelibill/ui`, `@intelibill/api` (workspace packages, resolved through `tsconfig.json` paths) |
| HTTP / async | Angular `HttpClient` with one functional interceptor, RxJS 7.8 |
| Build | `@angular/build:application` (browser build only) |
| Unit tests | `@angular/build:unit-test` with Vitest 4 and jsdom |
| Release tests | Playwright 1.62 (Chromium) |
| Runtime | `server.mjs` on Node 24 built-ins (`engines.node`: `>=24.0.0 <26`) |
| Package manager | Bun 1.3.11 (`cli.packageManager` is `bun`; never `npm` or `yarn`) |

There is no NgRx store, no Transloco/i18n layer and no service worker in this app.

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
│   └── app/
│       ├── app.ts, app.html, app.config.ts, app.css   # shell, providers, routes
│       ├── console-navigation.ts            # grant-filtered sidebar groups
│       ├── landing-page.component.*         # capability-driven overview
│       ├── core/auth/                       # session interceptor, cross-tab refresh coordinator
│       └── features/                        # accounts, admin-users, audit, auth, catalogue,
│                                            # coverage-exceptions, documents, payments, refunds,
│                                            # restrictions, security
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
| `bun run audit:release` | `ng build && bun x playwright test --config tests/release/playwright.release.config.ts` | Builds, then runs the Playwright release suite against the built files. |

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
  by `tests/release/static-server.ts` with API responses stubbed per test. Output goes to
  `test-results/release`.

## Notification preview localization (P07-01)

The read-only scheduled notification preview panel (`src/app/features/notifications/`, mounted inside Accounts status) uses the merchant-pinned `@ngneat/transloco` package with `AdminTranslocoLoader` and nine locale JSON assets (`src/assets/i18n/{en,hi,ta,te,bn,ml,kn,mr,gu}-IN.json`). Wider admin localization remains tracked under `#931`.

## Account access timeline (P07-04)

`/accounts/:accountId/timeline?shop=<id>` (linked from Accounts status after a lookup) shows the server-filtered
overview and paged decision history for Support, Billing, Licensing Manager and Security Administrator grants, with
exact UTC/IST source times, per-decision receipts and outstanding device permits. Select a shop name to open its scoped timeline.
Links open the permitted restrictions, reopening, payment, refund, transfer and replacement-exception workflows. Strings live under `reporting` in all nine locale files.

## Access and delivery attention (P07-07)

`/attention/access` (Operations → Access Attention, visible to Support, Billing, Licensing Manager, Security
Administrator and Platform Owner sessions) surfaces role-filtered stale acknowledgements (with saved-vs-applied
revisions and `Observed` vs `Unavailable` device permit windows without claiming immediate disconnected-device
revocation), ending exceptions, pending capacity changes (including merchant billing owner guidance), delivery dead
letters, and open reviewed administrator recoveries. Each row opens its existing authorized workflow via local
`RouterLink` mapping without duplicating mutations, and `/accounts` and `/security/recovery` revalidate linked focus
references under live authority (`/accounts` links carry the item `kind`, so dead-lettered capacity commands revalidate
as `DeliveryDeadLetter`). Strings and the navigation label live under `accessAttention` across all nine shipped
locales.

## Finance attention (P07-06)

`/attention/finance` (Billing & Plans → Finance Attention, Billing grant only) surfaces unresolved unknown captures,
unmatched money cases/referrals, unknown or failed refunds and missing accounting invoices, with server-side category
and optional account filters, cursor paging and explicit `invoiceIssuancePolicy` status (without inventing an invoice
SLA). Each row opens its existing authorized workflow (`/payments`, `/payments/review`,
`/payments/refunds/:account/:request/approve` or `/payments/documents`) via local `RouterLink` mapping without
duplicating mutation handlers. Strings and the navigation label live under `financeAttention` across all nine shipped
locales.

## Money report (P07-05)

`/reports/money` (Billing & Plans → Money Report, Billing grant only) shows verified gross receipts, confirmed refunds,
net confirmations and an always-unavailable bank settlement, then refunds not yet confirmed, unpaid orders and the
conditional forecast “If these open orders are paid in full”, with a paged drill-down filtered by IST date range,
currency and optional account. Each row shows its fact reference, booking time and evidence basis (provider capture,
capture-time fallback, manual receipt time, requested or approved refund amount, frozen order price). Strings, the
navigation label and the date and INR formats follow the selected shipped locale; strings live under `moneyReport` in
all nine locale files.

## Console navigation and language (P07-08)

The shell, the overview and the attention queues are translated into all nine locales. One active language from Transloco drives `<html lang>`, every language selector and the exact UTC/IST times. Below 960px, the drawer is a keyboard-modal dialog: it is inert while closed, traps Tab while open, and Escape returns focus to the toggle. A route change focuses the new page's heading. The finance target is shown in localized elapsed units. The browser matrix is `tests/release/p07-08-billing-navigation.spec.ts`. Details: [architecture](architecture_doc/architecture.md#console-navigation-and-accessibility-p07-08).

## Documentation

- [Architecture of this app](architecture_doc/architecture.md)
- [Shared web packages (`@intelibill/ui`, `@intelibill/api`)](../shared/architecture_doc/architecture.md)
- [Licensing backend](../../backend/licensing/architecture_doc/architecture.md)
- [Merchant web app](../intelibill/architecture_doc/architecture.md)
- [Licensing stack rollout and compose notes](../../../docs/licensing-rollout.md)

Billing and Licensing Manager users can expand email detail in the account notification preview.
It shows recorded attempts, timestamps and the SMTP outcome in the selected locale.
Local capture links search Mailpit by the message identifier. Support receives the operational preview.
A suppressed reminder shows its recorded reason in the selected language. The account preview includes this detail
for Billing and Licensing Manager sessions across all nine shipped locales.
