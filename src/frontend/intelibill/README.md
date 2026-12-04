# Merchant Web (`INVENTORY`)

The merchant web app of intelibill: point of sale, inventory, purchasing, customers and suppliers, tills, billing and offline selling for shop owners and staff. It is a client-rendered Angular PWA that talks to the merchant API ([`src/backend/intelibill`](../../backend/intelibill/README.md)).

In **Store → Subscription** (`/billing`), shop owners follow a single guided step-tabs hub (Billing account → Shop permission → Trial & plans → Status & bills), while staff see only operational shop access status with no commercial billing calls or pricing. Open an account's **Orders and payments** to find quotes and orders by plan, amount, date
and reference. Existing checkout links lead to payment confirmations, accounting invoice versions and
refund requests. Shop and billing account owners can share a coverage link from their authorized
page. The requester can sign in from the link, select a billing account and continue to the consent workflow.
Open billing screens update silently in place after catalogue publication, payment confirmation and membership changes.

## Stack

Angular 22.3 (standalone components, signals, `OnPush`, `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })`), NgRx 22.0, **Spartan/UI (`@spartan-ng/brain` 1.11)**, `@angular/cdk` 22.3, Tailwind CSS 4.3, `@lucide/angular` 1.84, `Chart.js` 4.6, `@jsverse/transloco` 8.4 (9 locales in `public/assets/i18n/`), TypeScript 6.0, Angular service worker wrapped by a protected API worker, IndexedDB for offline data, SignalR client, Vitest, Playwright. Shared workspace packages `@intelibill/ui` (Bazaar Ledger Helm · Palette A5 design system over `@spartan-ng/brain` 1.11, Light/Dark themes, keyboard shortcuts, and UI kit primitives backed by `BrnButton`, `BrnDialog`, `BrnAlertDialog`, `BrnCommand`, `BrnToggleGroup`; app shells and pages also use `BrnCollapsible`, `BrnSheet`, `BrnPopover`, `BrnTabs`) and `@intelibill/api` come from [`src/frontend/shared`](../shared/README.md). PrimeNG, `@primeuix/themes`, and PrimeIcons have been completely removed (PrimeNG 22+ moved to the commercial PrimeUI License, incompatible with `AGPL-3.0-only`).

**Bun `1.3.11` only** — never `npm` or `yarn`. The lockfile is the single `bun.lock` at the repository root, which also defines the workspaces.

## Layout

The sidebar and mobile menu group Stock & Supply, Money & Accounts, and Store into expandable cards. Opening a page expands its group. Counter links stay visible. Users can choose any of the five approved palettes (**IB-Default**, **Indigo Ink**, **Cobalt**, **Graphite**, **Lagoon**) alongside System/Light/Dark mode from the desktop topbar, sidebar profile menu, phone drawer, and public authentication/invitation pages; choices persist in the browser under `intelibill.merchant.palette.v1` independently of the brightness setting. Open dashboard charts recolour immediately with the selected palette and mode.

Merchant restores the saved palette and brightness from the first frame of sign-in. Missing, invalid,
or unreadable palette choices use **IB-Default**, with the saved brightness or the operating system
appearance. When storage rejects a write, the choice still applies for the current page.

| Path | Purpose |
|---|---|
| `src/app/core/` | Auth, guards, interceptors, shell layout, i18n, root state, IndexedDB storage, service-worker services |
| `src/app/features/` | One folder per feature area with its own routes, state and pages |
| `src/app/shared/` | Reusable components, forms, pipes, GST and quantity helpers, shared styles |
| `src/server.ts` | Express server: static files, deep links, `/api` and `/hubs` proxy |
| `service-worker/` | `protected-api-worker.js`, the wrapper around Angular's worker |
| `scripts/` | Service-worker finalisation, style and UI audits, test runner |
| `tests/ui-audit/` | Playwright suites (mocked, print, release, live, onboarding) |
| `public/` | Web manifest, icons, i18n JSON |
| `architecture_doc/` | Architecture and pattern docs for this project |

## Commands

Run from `src/frontend/intelibill`.

```bash
bun install
bun run start                 # dev server, http://localhost:4200
bun run build                 # ng build + wrapped service worker + server bundle
bun run serve                 # run the built server (dist/INVENTORY/server/server.mjs)
bun run test --watch=false    # all unit specs (Vitest)
bun run test --run <path-fragment>
```

## Serving and PWA

There is no server-side rendering. `bun run build` emits:

- `dist/INVENTORY/browser` — the application, served as static files.
- `dist/INVENTORY/server/server.mjs` — a small Express server that serves those files, answers deep links with `index.html`, and proxies `/api` and `/hubs` (including WebSocket upgrades) to `API_ORIGIN`. It listens on `PORT` (default `4000`).

The proxy puts the API on the origin that served the page, so there are no cross-origin requests and no CORS configuration.

Never ship Angular's bare `ngsw-worker.js`. `bun run build` wraps it with `service-worker/protected-api-worker.js` so that `/api` and `/hubs` always bypass the cache.

## Checks required when you change this app

```bash
# Templates, copy or public/assets/i18n/*.json changed: validates all 9 locales
bun run test --run src/app/core/i18n

# Duplicate style ceiling (15; only goes down)
bun run audit:styles:duplicates

# Production build (wraps ngsw-worker.js with protected-api-worker.js)
bun run build

# Scoped palette UI audits (desktop 1440x900 + phone 360x800; keep audit:ui:release opt-in)
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-matrix'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-adjustments.spec.ts tests/ui-audit/mock/inventory-batches-list.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-state'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/public-pages.spec.ts tests/ui-audit/mock/shell-layout.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-public|@palette-live'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/style-coverage.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-route'
UI_AUDIT_REQUIRE_BASELINE=1 bun x playwright test --config playwright.config.ts tests/ui-audit/login-page.spec.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@ib-default-baseline'
```

Do not run `bun run audit:ui:release` as part of routine changes; run it only when explicitly requested.

Run the same-origin palette storage check from this workspace. Its worker fixture builds both apps.

```bash
bun x playwright test --config playwright.config.ts --project=chromium-desktop tests/ui-audit/mock/palette-storage-sync.spec.ts
```

## Documentation

- [Architecture](architecture_doc/architecture.md): folder structure, routing and auth, state, storage, shop context transitions, protected API cache isolation, offline pack and printing, shared styles, feature notes, tests.
- [Patterns](architecture_doc/patterns.md): standalone components, feature-first layout, NgRx boundaries, interceptors, guards.
- Rollout and operations notes that span projects are in the repo-root [`docs/`](../../../docs), for example [`docs/operations/offline-sales.md`](../../../docs/operations/offline-sales.md).

## Shop registration directory

The shop switcher lists each shop’s name, city and stable reference. Owners see whether the latest registration has reached Licensing.

## Shop invitation onboarding

Opening an invitation link at `/invitations/accept` strips the single-use token from the URL fragment into same-tab `sessionStorage` and checks `POST /api/invitations/{id}/onboarding/context`. New recipients see **Set password and join shop** (`InvitationSetPasswordFormComponent`), complete onboarding via `POST /api/invitations/{id}/onboarding/complete`, and land directly in the inviting shop; existing accounts sign in and accept via `POST /api/invitations/{id}/accept` with explicit account-switching prompts when another account is signed in. Screens fall back to the verified email wherever a member has not yet added a name in Profile & security.

Receiving history identifies a lot by its receipt and batch. Till printouts lead with the recorded cashier, till name and business date. Expand the technical references on these screens to correlate a transaction with its stored evidence. A shop owner can request reopening from subscription status and receive a reference for the provider review.

## HSN and GST rate lookup

The form looks up HSN codes and GST rates when you leave the name field. A single match fills untouched fields.
In **Add New Product**, you can continue entering the barcode or description. If several matches are available,
they appear when you click or tab into **HSN Code**. Use the arrow keys and Enter, or click a row, to select a
code and rate together. Escape dismisses the list. Service forms display multiple matches when the lookup completes.
See [HSN and GST rate lookup](architecture_doc/architecture.md#hsn-and-gst-rate-lookup).
