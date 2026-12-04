# Merchant Web Architecture

> Architecture reference for the merchant Angular app (`src/frontend/intelibill`). For implementation patterns see [`patterns.md`](patterns.md). For commands see [`README.md`](../README.md). Shared workspace packages are documented in [`src/frontend/shared`](../../shared/architecture_doc/architecture.md).

## Stack

| Concern | Choice |
|---|---|
| Framework | Angular 22.3 — standalone components, signals, `OnPush`, `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })`, TypeScript 6.0 |
| Rendering | Client-side only — the app is served as static files by a small Express server that proxies `/api` and `/hubs` |
| PWA | Service worker + web manifest (`ngsw-config.json`) |
| UI & Charts | `@intelibill/ui` (Bazaar Ledger Helm · Palette A5, Light + Dark themes), Spartan/UI (`@spartan-ng/brain` 1.11), `@angular/cdk` 22.3, Tailwind CSS 4.3, `@lucide/angular` 1.84, `Chart.js` 4.6 (PrimeNG, `@primeuix/themes`, and PrimeIcons removed — PrimeNG 22+ moved to the commercial PrimeUI License, incompatible with `AGPL-3.0-only`) |
| State | NgRx 22.0 — root store + feature providers |
| Data / Auth | HttpClient with interceptors (JWT bearer + 401 refresh) |
| i18n | `@jsverse/transloco` 8.4 — HTTP-loaded JSON translation files (9 locale files under `public/assets/i18n/`) |
| Package manager | **Bun only** (`1.3.11`, pinned in `package.json`) — no npm/yarn |

## Folder Structure

```
src/frontend/intelibill/src/app/
├── app.config.ts          # Global providers: router (emptyOnly paramsInheritanceStrategy), HTTP interceptors, NgRx, Transloco, SW
├── app.routes.ts          # Public auth routes + guarded shell
├── core/
│   ├── auth/              # Auth service, storage, endpoint constants, session models
│   ├── context/           # Shop context transitions
│   ├── guards/            # authGuard (protects shell routes)
│   ├── i18n/              # Transloco setup, language constants, LocalizationService, locale coverage spec
│   ├── interceptors/      # authInterceptor (bearer token + 401 refresh), HTTP loading tracker
│   ├── layout/            # ShellComponent, SidebarNavComponent, MobileNavComponent, ShellMenuService, ShellShortcutsService, shell.routes.ts
│   ├── service-worker/    # Offline pack and protected-cache migration services
│   ├── services/          # Cross-feature services (audio, barcode, camera, catalog sync, offline intents)
│   ├── state/             # Root NgRx reducers/actions (appShell, httpUi)
│   ├── storage/           # IndexedDB services: product catalog, sales cart, inventory draft, offline pack status
│   └── styles/            # Core style helpers
├── features/              # One folder per area, each with its own routes, state and pages:
│                          # auth, bank-accounts, billing, customers, dashboard, discounts, expenses,
│                          # expiry, inventory, not-found, purchase-orders, sales, services, shops,
│                          # supplier-returns, suppliers, tills, users
└── shared/                # accessibility, components, forms, gst, models, pipes, quantity, styles, utils
```

Outside `src/app`: `src/server.ts` (static file server and `/api` + `/hubs` proxy), `service-worker/`
(the protected API wrapper worker), `scripts/` (build finalisation, style and UI audits, test runner),
`tests/ui-audit/` (Playwright suites) and `public/` (manifest, icons, i18n JSON).

## Routing and Auth Flow

1. Public routes: `/login`, `/register/*`, `/auth/verify-email`, `/invitations/accept`
2. Shell and all app routes protected by `authGuard`
3. On bootstrap, `APP_INITIALIZER` restores auth session from storage
4. `authInterceptor` attaches bearer token; on 401 attempts one silent refresh (loop prevention included). Public invitation onboarding endpoints (`POST /api/invitations/{id}/onboarding/context` and `/complete`) omit the Bearer header and skip 401 refresh; `/complete` is classified as session-installing so the returned session passes through the standard `ShopContextService` transition.
5. Failed refresh clears session and redirects to `/login`
6. Default authenticated route redirects to `/users`
7. `AcceptInvitationPageComponent` observes `ActivatedRoute.fragment` with a monotonic generation guard to handle fresh links on an already-mounted route and discard stale responses, rendering `InvitationSetPasswordFormComponent` for `SetPassword` invites and retaining same-tab `sessionStorage` state across login or explicit account switches.

## State Architecture

- **Root store** (always loaded):
  - `appShell` — layout / sidebar UI state
  - `httpUi` — pending request counter (drives global loading indicator)
  - `authRegistration` — register form submit/error state
- **Shell-scoped feature state** (provided lazily at the shell route, shared across child pages):
  - `shops`, `users`, `suppliers`, `inventory`, `customers`, `sales`, `expenses`, `bankAccounts`
- Component-local state for simple UI-only cases; NgRx for anything shared or async

## Key Services (core/services)

| Service | Purpose |
|---|---|
| `ProductCatalogSyncService` | Streams item catalog from backend SSE endpoint into IndexedDB |
| `BarcodeDetectorService` | Wraps browser BarcodeDetector API for scanning (barcode cache + lookup) |
| `CameraStreamService` | Manages camera access for barcode/inventory capture |
| `AudioService` | Plays feedback sounds (e.g., scan beep, transaction confirm) |

## IndexedDB Storage (core/storage)

| Service | Store | Purpose |
|---|---|---|
| `ProductCatalogIndexedDbService` | `product-catalog` | Offline item catalog synced from backend stream |
| `SalesCartIndexedDbService` | `sales-cart-by-owner` (DB v2) | Persists the in-progress POS cart per user + shop (`ownerKey`); the shop-keyed v1 `sales-cart` store is no longer read |
| `InventoryDraftIndexedDbService` | `inventory-draft` | Persists in-progress inbound stock entry |
| `CheckoutIntentIndexedDbService` | `checkout-intents` | Frozen online checkouts (`prepared → sending → uncertain → confirmed/rejected`), stored before the sale POST; `CheckoutIntentService` replays the stored request on retry and never deletes an unresolved intent |

## Offline Reconciliation Console

`/sales/offline-reconciliation` (`features/sales/pages/offline-reconciliation-page`, data via
`OfflineReconciliationService`; linked from the menu and sales history). Every role sees it; actions
follow the server's `availableActions`. Backend rules: `src/backend/intelibill/architecture_doc/architecture.md` § Offline Reconciliation.

- **Device queue** is live from `OfflineSalesQueueSyncService.unsentSales` for the active shop and this
  browser's device id: Pending/Failed invoices are transport retries, NeedsReview opens its case, and
  another user's invoices are listed as awaiting their issuer.
  Automatic and bulk retries (`isOfflineSaleSyncRetryable`) never resend held invoices.
- **Issuer stamping.** Every queued invoice carries `issuedByUserId` and the `calculationVersion` it was
  priced under; queue sync submits only the signed-in user's invoices (`isSubmittableBy`).
- **Cases** show a status filter, paging, the frozen invoice, reason, differences, people ("unknown
  user" for non-members), the invoice number reservation window, and the audit trail, plus a resolve
  form. State is shown only from the last server response; offline display never claims a resolution.
  When no action is offered the note is role-specific: owners/managers read that none is available,
  staff that an owner or manager may have more options.
- **Link actions** (`LinkStockCorrection`, `LinkExistingSale`) pick from the server's `linkCandidates`
  in a select (adjustment number, quantity and date, or invoice number and date); there is no free-text
  id, and only an offered candidate is ever sent. With none, the form says what to do (record a Found
  stock or Other gain increase of at least the missing quantity on the batch, or wait for the sale to
  post) and offers "Reload case".
- **Support bundle.** Anyone can export this browser's undelivered invoices (Pending, Syncing, Failed,
  NeedsReview, any issuer) for the active shop (`buildSupportBundle`): parts of at most 100 invoices and
  1,900,000 UTF-8 bytes, each a complete bundle with its own checksum over its `invoices` text, named
  `offline-recovery-<deviceId>-<yyyyMMddHHmm>.json` or `...-part<N>-of-<M>.json`. Every part is
  downloaded, then the page asks the user to confirm the files were saved; only that confirmation
  records the export (`lastSupportExport.v1:<shop>:<device>` in localStorage: every part's checksum and
  the client sale ids). Discarding records nothing. Owners/managers import one file at a time; imports
  always open a review.
- **Hand-off notice** covers the active shop on this browser only, and says so: it is safe to clear or
  retire when every unsynced invoice of this shop and device is in the last confirmed export (or there
  are none). Invoices of other shops billed on the same browser are not counted; the user must switch
  to each shop and check there.

## GST Documents and Tax Profile

- **Prints from the snapshot.** The A4 and thermal invoices (`sale-invoice-a4`, `sale-invoice-thermal`,
  helpers in `sale-invoice-document.util.ts`) render an issued sale only from `sale.document`: seller and
  buyer blocks, place of supply, the title for its document type, HSN/SAC, UOM, taxable value, the
  CGST/SGST/UTGST/IGST rows and declarations. Live shop details are used only for a sale without a
  document, which carries the "posted without a GST document" note (the API reports every such sale as
  legacy, including an offline sale posted under review). A redeemed credit note counts toward part
  payment; the settlement row lists the credit notes redeemed on this sale (`creditNoteRedemptions`).
- **Tax profile & shop settings.** Shop management lives on a dedicated routed page (`/shops/settings`,
  deep-linkable via `?tab=general|tax|bank|operations|offline-team`) with Stripe-style two-column setting
  cards. `shop-tax-profile-form` (owner only) uses progressive GST disclosure (hiding GSTIN and e-invoicing
  for unregistered shops and tucking the invoice series code under an advanced toggle) and saves through
  `PUT shops/{id}/tax-profile` on its own. Adding a shop uses a left-rail two-step `ib-dialog`
  (`create-shop-overlay`: Step 1 Basics & Address, Step 2 GST & Invoicing) that syncs state to GST state
  and sends the tax fields as `taxProfile`. The general profile section hides the GSTIN and sends the
  shop's current one back, since the server refuses a different GSTIN once a profile is declared. Both
  forms keep unsaved edits when the other's save refreshes the shop details.
- **Customer GSTIN.** Add/edit customer validate the GSTIN check digit and state prefix and that it
  matches the chosen state. Edit sends `''` to clear a GSTIN or state: the server keeps a field that is
  absent or null.
- **Errors.** `Invoice.*` refusals map through `sales/utils/invoice-error-keys.ts`; shop tax codes through
  `shops.effects.ts`.

## Offline Invoice Printing

- **Frozen at finalization.** `OfflineSaleFinalizationService` builds the queued sale's `document` (snapshot
  version 2) with `buildOfflineInvoiceDocument`, a port of the server's `InvoiceDocumentBuilder.Build`, from
  the seller profile the consumed lease froze (`InvoiceLeaseDto.sellerProfile`) and the snapshot customer's
  GSTIN, state and address. Prints and reprints render only that document. Both builders run
  `tests/contracts/offline-invoice-document-v2.json`, so the copy handed over matches the document the
  server issues on sync. A sale that cannot be issued is refused with the server's `Invoice.*` code and
  its number goes back to the lease; so is a lease with no profile (re-enable offline billing online; the
  POS says so while online) and a customer missing from the snapshot.
- **Legacy rows** (queued before documents) print the priced bill with a note that it is not a GST
  document copy and a link to reconciliation; no seller identity is taken from the live shop.
- **Access.** `sales/:saleId/print` uses `offlineInvoicePrintGuard`: a server sale needs normal sign-in;
  `offline=1` may also open while the API is unreachable, under the offline grace, when
  `OfflineInvoiceAccessService.read` grants that invoice: the active session's own shop and device, its
  issuer (or, on a live session only, an owner or manager), re-checked after the IndexedDB read. A refusal
  from a reachable server sends the user to sign in.
- **Printing** opens the dialog once after render and font loading; "Print again" only reopens it. The
  queue delivery state is shown beside the invoice on screen and never printed. A blocked print window
  leaves a link in the offline confirmation.

## Shop Context Transitions

A tab works as one owner, `ScopeOwner { userId, shopId }`, held by `ShopContextService` (`core/context`)
with a tab-local `epoch`.

- **One write path.** Every session `AuthSessionService` installs (sign-in, switch and shop creation via
  `applyAccessScope`, renewal, `SESSION_UPDATED`/`SESSION_CLEARED` from another tab, sign-out) goes through
  `ShopContextService.transition`. A change of owner, in order: bumps the epoch, hides routed content in the
  shell (`transitioning`), runs `onDetach` hooks while the old session is still installed, dispatches
  `ShopContextActions.scopeChanged` (`scopeResetMetaReducer` resets every slice but `appShell`, `httpUi` and
  `authRegistration`), and installs the session. Between two signed-in owners the app then restarts at `/`
  (`AppReloadService`, after the detach saves settle or `RESTART_SAVE_WAIT_MS`), so routes and guards re-run
  for the new role. A sign-out does not restart: the shell shows `shell.signedOut` and navigates to `/login`
  itself when no caller did. Renewals and preference saves that keep the owner change nothing else.
- **Switching.** `ShopsEffects.switchActiveShop$` and `createShop$` first await `prepareToLeave()`: it refuses
  while an owner-bound write holds a `beginMutation()` lease (`errors.shops.switchBlockedByPendingOperation`)
  or a non-empty draft cannot be saved under its owner (`errors.shops.switchDraftSaveFailed`).
  `applyAccessScope` refuses an answer whose `scopeVersion` is older than the installed token's
  `scope_version` claim, or that was requested from another device session.
- **Late answers.** `authInterceptor` records the epoch a request left under. For API requests other than the
  session-installing ones (login and confirm endpoints, token refresh/revoke, `shops/switch`, `POST shops`), an
  answer arriving after the epoch moved completes without a value; requests carrying `REQUEST_SCOPE`
  (`scopedRequestContext(owner)`) get `StaleScopeError` instead, and are refused unsent
  (`ScopeMismatchError`) whenever their owner is not the tab's. A 401 for a scope already left is neither
  renewed nor turned into a sign-out, and a renewal that comes back in another shop or account reports the
  request's failure without clearing that (valid) session. The catalog stream (`fetch`, outside the
  interceptor) checks the epoch after every await and cancels itself.
- **Owners of work.** `SaleCartStateService` keeps the owner its rows were loaded for, saves under it, and
  detaches on every transition (load dropped, rows saved then cleared). A failed save, or a draft that could
  not be read (never overwritten), shows `sales.newSale.draftSaveFailed`. Checkout intents, bulk-intake
  chunks and offline-sync batches are sent with their owner; checkout and intake also hold a mutation lease.
  An answer lost to a move leaves the intent `uncertain` (`recordSaleDetached`), the intake submission stored,
  or the offline invoices `Failed` (`offline_sync.scope_changed`, retried by their issuer) — never another
  owner's draft rewritten or a verdict applied under another token.

## Guided Merchant Onboarding

The active-shop menu opens `/shops/setup` for a live member. At the application root only, an owner's lightweight preference lookup can select setup after the normal scope restart. Existing shops default to their usual entry, and direct routes keep their destinations. Setup reads current facts on entry, refresh and return from shop settings. Catalog and stock actions open the existing inventory, intake and services pages.

Setup HTTP reads capture the owner and tab epoch, cancel on scope change, and clear page state on detach. Preference writes use the captured request scope, hold a scoped mutation until their outcome, and compare the last read version. A conflict refreshes the saved facts and offers an explicit retry or exit. The authenticated sample route uses the same A4 and thermal presentation as the issued document, with a sample banner and without the invoice number or payment and signatory sections. Preview and print require no acknowledgement.

Run `bun run build && bun run audit:ui:onboarding` for the isolated browser journey. See [Guided merchant onboarding rollout](../../../../docs/guided-merchant-onboarding-rollout.md).

## Protected API Cache Isolation

An answer under `/api` or `/hubs` belongs to the user and shop that asked for it, and every cache keys what it
stores by URL. Builds up to `fbff57b09` declared an `api-fresh` data group over `/api/**` (1 h, 8 s timeout,
`ignoreVary`), so a slow request in shop B was answered with shop A's stored body. Nothing in the service worker
may hold a protected answer now:

- **Worker.** `bun run build` runs `build:worker` (`scripts/finalize-service-worker.mjs`) after `ng build`. That
  step moves Angular's worker to `ngsw-angular-worker.js` and publishes `service-worker/protected-api-worker.js`
  as `ngsw-worker.js`, the URL every build has registered. The wrapper's `fetch` listener runs before Angular's.
  For a same-origin request under `/api/` or `/hubs/`, it calls `stopImmediatePropagation()` without
  `respondWith`, so the browser fetches it from the network and no app version's rules see it. On activation it
  empties and deletes the legacy protected caches. It answers the `PROTECTED_WORKER_QUERY` message, which an
  earlier worker at the same URL cannot. A tab keeps the app version it loaded with, and that version's data
  groups, until it reloads, so the configuration change alone would leave an open old tab exposed. Once the
  wrapper is installed, Angular's code in it takes control of every open tab (`skipWaiting` + `clients.claim`),
  old ones included. Keeping the URL is what makes this stick: the browser's own update check on any in-scope
  navigation installs the wrapper, and an older page that registers `ngsw-worker.js` again cannot reinstate
  Angular's bare worker.
- **Configuration.** `ngsw-config.json` has no data groups, and `navigationUrls` excludes `/api/**` and `/hubs/**`.
  `scripts/tests/ngsw-config.spec.ts` compiles the config with Angular's own `Generator` and fails if any rule
  covers a protected URL. A future per-feature API cache needs its own identity and tenant design; generic
  authenticated GET caching never comes back.
- **Requests.** `authInterceptor` sends the bearer token only to `API_BASE_URL` (`classifyApiRequest`); anything
  else goes out untouched, with no refresh on its 401. Same-origin API requests also carry `ngsw-bypass: true`,
  which every Angular worker honours before matching a rule, so this build's own requests never reach an old
  worker. Raw `fetch` callers (catalog stream, offline snapshot, ping) use `withServiceWorkerBypassQuery` and
  `cache: 'no-store'`. The API answers every `/api` and `/hubs` response `Cache-Control: no-store`
  (`ProtectedResponseCacheMiddleware`, ahead of the error handler). Angular's worker ignores that header, so it
  protects the browser HTTP cache only.
- **Migration.** `ProtectedCacheSafetyService.start()` runs from the app initializer without blocking it.
  `ProtectedCacheMigrationService.ensureSafeVersion()` returns `safe | reloadRequired | blocked`:
  - It asks the registration's active worker the isolation query (`WORKER_QUERY_TIMEOUT_MS`). If no answer comes,
    it calls `registration.update()` and waits up to `WORKER_HANDOVER_TIMEOUT_MS` for the wrapper to activate.
  - It purges the caches `isLegacyProtectedCacheName` names (Angular 21's `ngsw:<scope>:<v>:data:<group>:cache`
    and `ngsw:<scope>:db:<v>:data:<group>:{age,lru}` for `api-fresh`, `ping-no-cache` and
    `offline-sales-api-no-cache`), emptying each one before deleting it.
  - It re-checks whenever another worker takes control (`controllerchange`) and asks for the current script
    again. An open page of this build undoes a mid-rollout flip to an old instance once that request reaches an
    instance of this build.
  - It purges again on every change of owner (`onDetach`, which a restart waits for). That keeps earlier answers
    off disk, but a page cannot stop a running old worker from replaying an answer it holds open. Only replacing
    that worker does.
  - App asset caches, other caches and IndexedDB are never touched, so queued invoices and drafts survive.
    Requests never wait on the state: `reloadRequired` and `blocked` only show the shell's `shell.cacheSafety.*`
    notice with a reload button. Development builds (worker disabled) leave any worker alone. Never advise
    clearing all site storage.
- **Coverage.** A tab still running an older build is protected once a page of this build loads anywhere in that
  browser, or the browser makes its next update check of `ngsw-worker.js` (any in-scope navigation). Until then,
  only that tab's own requests can be answered from its old caches.
- **Serving.** `src/server.ts` revalidates `index.html`, `ngsw.json`, `ngsw-lite.json`, the worker scripts and
  `manifest.webmanifest` on every load (`server-cache-policy.ts`); hashed bundles keep `max-age=1y`.
- **Rollback and kill switch.** Never deploy Angular's bare worker at `ngsw-worker.js` again, so never roll back
  below this change. The browser's update check would install it in every tab, and any bare worker re-reads the
  stored manifests of earlier versions (with their `/api` rules) for tabs still assigned to them. A rollback build
  must keep `build:worker`. Angular's kill switch still works at the same URL: serve `safety-worker.js` as
  `ngsw-worker.js`. It deletes every `ngsw:` cache, the app shell included, so offline billing cannot open while it
  is served. Queued sales in IndexedDB survive. Each page load registers it again, and it unregisters itself again.
- **Proof.** `bun run build && bun run audit:ui:release` (`tests/ui-audit/release/`) runs the built worker in
  Chromium against a legacy deployment: Angular's bare worker and the old configuration served over the current
  build files. No old app code runs; old-code requests are raw `fetch` calls without the bypass header. A control
  test reproduces the old leak. The other tests cover:
  - a slow cross-shop request;
  - a new user offline;
  - the first load of this build replacing the worker under an open old tab;
  - a lone old tab covered by the browser's update check;
  - an older page re-registering the URL mid-rollout (no script fetch);
  - a mid-rollout flip undone by the open app tab's own migration;
  - queued sales surviving the purge;
  - the shell opening offline while the API fails closed;
  - the production interceptor's headers.

## Shell, Theme and Keyboard Shortcuts

- **Navigation & shell (`core/layout/`).** Desktop uses a pinned 224 px Bazaar Ledger sidebar (`IB` mark, collapsible rail, primary `+ New Sale (F2)` CTA, an always-visible Counter group and three role-filtered `BrnCollapsible` groups — Stock & Supply including `/supplier-returns`, Money & Accounts, and Store including unified **Subscription** `/billing` — and a `BrnPopover` bottom profile/language menu) paired with a 54 px topbar (`⌘K` command-palette trigger, calm Online/Offline Ready pill, 44 px+ `BrnPopover` active-shop switcher, `<ib-theme-toggle>`, and `?` shortcuts trigger). When the active shop has no active trial or paid subscription, `ShopSubscriptionRibbonComponent` renders a slim, non-intrusive top cue (hidden on `/billing` routes) backed by `ShopSubscriptionCueService` (operational shop-status endpoint only; silent on verification outages) alongside a dot indicator on **Store → Subscription**. `@media print` hides shell chrome so shell-mounted printable pages (including `/supplier-returns`) print cleanly. On phones, `MobileNavComponent` renders a 4-tab bottom bar and a Spartan `BrnSheet` navigation drawer (portaled with CDK focus trap and backdrop dismissal). The drawer reuses `SidebarNavComponent`. Each expandable group uses the shared `.ib-panel` surface and an `ibButton` trigger. Feature screens reuse `@intelibill/ui` Helm primitives (`BrnButton`, `BrnDialog`, `BrnAlertDialog`, `BrnCommand`, `BrnToggleGroup`) alongside app-level `BrnPopover` (`SalesExportToolbarComponent`), `BrnCollapsible` (`BatchRowFormComponent`), and `BrnTabs` (`PhoneVerificationPageComponent`).
- **Theme & palettes.** `app.config.ts` registers `IB_THEME_APP_ID` as `'merchant'` and eagerly injects `IbThemeService` in `initializeAppServices()` so even routes without `<ib-theme-toggle>` (such as direct wildcard `/not-found` entry) apply the stored palette and react to same-origin `storage` updates while open. `IbThemeService` (`@intelibill/ui`) defaults to `'system'` (`prefers-color-scheme`) and `'ib-default'`, persists brightness overrides (`system | light | dark`) under `intelibill.theme.v1`, and persists the validated Merchant palette ID (`ib-default | indigo-ink | cobalt | graphite | lagoon`) under `intelibill.merchant.palette.v1`, setting `data-theme` and `data-palette` on `<html>`. All ten Merchant `<ib-theme-toggle>` callers — desktop topbar (`shell.component.html`), sidebar profile popover (`sidebar-profile-menu.component.html`), phone drawer (`mobile-nav.component.html`), the six auth pages (`login`, `register`, `forgot-password`, `reset-password`, `phone-verification`, `verify-email`), and `accept-invitation-page.component.html` — supply localized labels (`shell.theme.appearance`, `shell.theme.label`, `shell.theme.palette`). The active sidebar link stripe (`sidebar-nav.component.scss`) stays terracotta (`--ib-nav-active-indicator`) across palettes; `.ib-auth-visual` retains its IB-Default dark terracotta panel for `ib-default` and maps to `--ib-rail`, `--ib-ink`, `--ib-ink-2`, and `--ib-primary-ink` for non-default palettes, while `.ib-lang-pick:focus-within` shows the active `--ib-primary` focus ring; `Alt+Shift+M` cycles brightness while preserving the selected palette; `@media print` forces light paper ink so invoices always print cleanly. Dashboard Chart.js canvases react to palette and resolved mode changes, using shared colour roles while retaining the original IB-Default chart colours.
- **First paint.** `src/index.html` loads the shared versioned `ib-theme-startup.v1.js` asset with the
  Merchant identity. Before Angular starts, it restores the palette and mode and applies the screen
  canvas, native colour scheme and browser theme colour. `IbThemeService` keeps them aligned after
  bootstrap. The full offline pack prefetches the script through its root JavaScript glob. Unreadable
  browser storage falls back to IB-Default and the system mode. Merchant can still render sign-in
  with an empty remembered identifier and the default locale.
- **Palette surface coverage & documented exceptions.** Scoped Playwright UI audits verify all **67** destinations in `tests/ui-audit/route-manifest.ts`:
  - **Ten-way feature matrix (`@palette-matrix`):** `inventory-list.spec.ts` and `new-sale-pos.spec.ts` exercise all 5 palettes × 2 resolved modes on desktop (`1440×900`) and phone (`360×800`), covering populated inventory (healthy, `runningLow` Reorder, `critical` Out of Stock, prices, stock value, checkbox/focus, busy `.ib-skeleton` gradient, open Add Product dialog with live sibling-tab updates) and taxed POS checkout (`₹286.02` subtotal, `₹51.48` tax, `-₹37.50` discount, `₹337.50` total, `₹100` paid, `₹237.50` due, UPI pressed state, invalid/disabled states, and live sibling-tab updates while the batch picker is open).
  - **Controls & feedback (`@palette-state`):** `inventory-adjustments.spec.ts` and `inventory-batches-list.spec.ts` verify mapped `--ib-primary`/`--ib-muted`/`--ib-surface` roles, pointer-held `.ib-btn--primary:active` (`--ib-primary-active`), enabled/hovered solid-danger contrast (`--ib-danger-on-solid`/`--ib-danger-hover`), CDK lookup menus, currency prefixes, and status/alert toasts with icons.
  - **Public, wildcard & open navigation (`@palette-public`, `@palette-live`):** `public-pages.spec.ts` and `shell-layout.spec.ts` cover all 7 public auth/invitation routes, direct wildcard entry with live sibling-tab updates, touch-enabled 360 px drawer + bottom rail, desktop profile swatch-bar live updates, terracotta active stripe preservation, Escape, and focus return.
  - **Cross-tab storage.** `palette-storage-sync.spec.ts` opens two Merchant sign-in tabs and one Provider Console sign-in
    tab on one origin using the Licensing appearance profile fixture. It checks native storage delivery for palette
    selection, key removal, unrelated keys, and an origin-wide clear. Key removal preserves the shared mode.
    Clearing storage resets the receiving tabs to IB-Default and System.
  - **Remaining route sweep (`@palette-route`):** `style-coverage.spec.ts` sweeps all 54 shell routes and 5 standalone print/sample routes under Cobalt Light (desktop) and Lagoon Dark (phone), plus Manager/Staff allowed and redirected paths (including Owner/Manager-guarded `/services`), writing separate evidence to `.ui-audit/palette-routes/`. The 5 standalone print/sample routes (`shops/setup/sample`, `tills/sessions/:id/print`, `sales/:saleId/print`, `sales/credit-notes/:code/print`, `inventory/purchase-orders/:purchaseOrderId/print`) are explicit exceptions whose `@media print` light-paper rendering (`#FFFFFF`/`#18181B`) is preserved. Legacy Prime-era selectors in `core/layout/shell-global-styles/` (`checkout-contrast.css`, `shell-menus.css`, `shell-navigation.css`) and `_button-mixins.scss` do not match mounted Spartan DOM; avatar identity palettes and print ink remain intentionally outside palette token overrides.
  - **IB-Default visual baseline (`@ib-default-baseline`):** `login-page.spec.ts`, `inventory-list.spec.ts`, and `new-sale-pos.spec.ts` compare 12 deterministic light/dark desktop/phone PNGs against approved references under `.ui-audit/baselines/` (required `matched` when `UI_AUDIT_REQUIRE_BASELINE=1`).
- **Shortcuts & command palette.** `ShellShortcutsService` binds `IbShortcutRegistryService` to `<ib-command-palette>` (`BrnDialog` + `BrnCommand`, `⌘K`/`Ctrl+K`), `<ib-shortcuts-dialog>` (`BrnDialog`, `?`), and `<ib-kbd>` badges mounted in `ShellComponent`. Global shortcuts cover `F2` (New Sale), `Alt+D` (Dashboard), `Alt+I` (Products), `Alt+S` (Sales History), `Alt+T` (Tills), `Alt+C` (Customers), `Alt+E` (Expenses), `Alt+P` (Purchase Orders), and `Alt+M` (cycle theme), complemented by per-screen shortcuts (`/`, `N`, `R`, `F4`, `F8`, `Mod+Enter`).

## Shared Styles

Repeated component styles live once, in a lazily delivered UI kit; component files keep only what is unique.

- **Design system & layers.** Direction A — Bazaar Ledger Helm · Palette A5 (Slate & Terracotta) over Spartan/UI (`@spartan-ng/brain` 1.11) + `@angular/cdk` 22.3 + Tailwind CSS 4.3. Semantic `--ib-*` custom properties (Light root baseline, `:root[data-theme='dark']` Dark theme, `@media print` light paper ink) plus backward-compatible `--app-*` aliases live in `@intelibill/ui/styles/tokens.css` (`src/frontend/shared/ui/styles/`, beside `fonts.css` and `base.css`); `src/styles.css` imports `fonts.css`, `@angular/cdk/overlay-prebuilt.css`, `tailwindcss`, `tokens.css`, and `base.css` so they ship with the first load. The admin app imports the same five files. The six shared kit families (`ib-page-heading`, `ib-panel`, `ib-form-section`, `ib-controls`, `ib-table`, `ib-overlays`) and `ui-kit-layer-order.css` (`@layer primeng, ib-base, ib-kit;`) also live in `@intelibill/ui/styles/`; the merchant ui-kit files `@import` them. Kit classes use the `ib-` prefix so a generic component class (`.actions`) can never pick up a kit rule. Cascade order, pinned by `tests/ui-audit/mock/ui-kit-cascade.spec.ts`: `theme, base, primeng, properties, components, utilities, ib-base, ib-kit`, then unlayered component styles. The global `h1`-`h6`/`p` resets are in `@layer ib-base`, so a kit margin or font beats them and Tailwind utilities; any unlayered component rule beats the kit, whatever its specificity.
- **Delivery.** `UiKitStylesComponent` (`shared/styles/ui-kit/`, selector `app-ui-kit-styles`, empty template, `ViewEncapsulation.None`) lists one stylesheet per family and is the shell's first child, so the kit lands in the shell's lazy chunk, never on `/login`. Angular removes a component's styles with its last instance, so pages outside the shell render a host of their own. `AuthKitStylesComponent` (`ib-auth.scss`, which `@use`s `@intelibill/ui/styles/ib-select-panel.css` for the shared Appearance popover pane without pulling shell overlays) does the same for the public auth and invitation pages. Signed-in-only global rules live in `ShellGlobalStylesComponent` (`core/layout/shell-global-styles/`, unlayered).
- **Families.** Overlay frame (`ib-overlay*`), page heading (`ib-page-title`, `ib-eyebrow`, `ib-subtitle`), summary cards, directory panel (`ib-panel*`), meta/metric chips, form section, search shell, editor dialog (`ib-editor-dialog-*`), controls (`ib-controls`), tables (`ib-table`), overlays/dialogs (`ib-overlays`), auth pages. Variants stay in the component as small unlayered overrides; where tests or remaining rules use an old class name the template keeps it beside the `ib-` one.
- **Fonts.** Self-hosted WOFF2 files (`Plus Jakarta Sans` 500–800 and `IBM Plex Sans` 400–700) live in `src/frontend/shared/ui/fonts/` and are copied into `fonts/` via `node_modules/@intelibill/ui/fonts` in `angular.json` (`optimization.fonts: false`).
- **Not moved.** Rules a layered kit rule would no longer beat (an element rule such as `label` or a component's own `.field label`), unencapsulated pages whose global rules apply while open, and intentional per-page layout variants.
- **Page loading skeletons.** Page and panel loading states standardize on `.ib-skeleton` via the shared `PageSkeletonComponent` (`shared/components/page-skeleton/`, variants `dashboard | table | cards | kpi | detail | panel`) rather than page-level spinners, while inline button/search/camera indicators stay inline.
- **Guard.** `bun run audit:styles:duplicates` (`scripts/audit-duplicate-styles.mjs`) fails when a rule block of 3+ declarations repeats word for word in 4+ component stylesheets more often than the ceiling in `scripts/audit-duplicate-styles.ceiling.json` (`16`, down from `27`, originally `64`); custom properties defined on `:root` (`--ib-*` and `--app-*`) are resolved before comparing.

## Offline Pack

The app's own files are cached for offline use only on a device where offline billing is enabled for some shop.
Every other device downloads nothing in the background and relies on ordinary HTTP caching (hashed bundles are
immutable for a year).

- **Two manifests.** `scripts/finalize-service-worker.mjs` (`build:worker`) keeps Angular's `ngsw.json` as the
  full pack (`app` group: every `/*.js`, `/*.css`, `index.html`; `offline` group: `/fonts/*.woff2`,
  `/media/*.woff2`, all `/assets/i18n/*.json`, `/icons/*.png`, `/illustrations/*.svg`; both `prefetch`) and writes
  `ngsw-lite.json`: the same manifest with no asset groups, no hashes and `navigationRequestStrategy: freshness`.
  Both carry `appData.buildId` (SHA-1 of the hash table, so `timestamp` alone never makes a new build) and
  `appData.offlinePack: full|lite`. Both are revalidated on every load (`server-cache-policy.ts`).
- **Manifest switch.** The page writes one word, `on` or `off`, into Cache Storage `intelibill:offline-pack:state`
  under key `intelibill-offline-pack-state` (`core/service-worker/offline-pack-flag.ts`; not `ngsw:`-prefixed, so
  Angular's clean-up never deletes it; no user or shop data). Before `importScripts`, the wrapper
  (`service-worker/protected-api-worker.js`) wraps `self.fetch`: a same-origin `GET` of `ngsw.json` is answered
  with `ngsw-lite.json` (same cache-bust query) only when the flag is exactly `off`. A missing or unreadable flag
  means full, so a device that had the pack before this existed keeps it even if the worker updates before a page
  writes the flag; a lite answer of 404 (a server without `ngsw-lite.json`, mixed rollout) falls back to the full
  manifest (a 404 would make Angular wipe its caches). Any other failed lite answer goes to Angular as it is: a
  503/504 aborts the check as offline and keeps the installed version, other errors fail the check, and a device
  that chose lite never downloads the pack over a server error. Every other request passes through with its own arguments; `/api` and `/hubs` never reach Angular
  (§ Protected API Cache Isolation). `scripts/tests/offline-pack-worker.spec.ts` runs the wrapper with Angular's
  real worker behind it; `angular-worker-manifest.spec.ts` pins how Angular fetches the manifest.
- **Flag reconciliation.** `OfflinePackUpdateService.start()` (app initializer, imported on demand, never awaited)
  first writes `on` when `OfflineSalesDeviceSettingsStorage.anyShopEnabled()`, explicit `off` otherwise, then asks
  the worker to check. When the device settings cannot be read (`anyShopEnabled()` null: localStorage blocked or
  throwing) the flag and status are left as they are: reconcile, `release()` and the periodic re-verify never
  drop a pack over a storage error.
- **Enabling** (`OfflineSalesDeviceEnablementService.enableForShop`, step `appPack` before `snapshot` and `lease`,
  exposed as `step()` for both entry points). `OfflinePackService.prepare()`: free space via
  `navigator.storage.estimate` (needs `OFFLINE_PACK_MIN_FREE_BYTES`, 25 MB), best-effort
  `navigator.storage.persist()`, flag `on`, registers `ngsw-worker.js` itself if the app has not yet (it registers
  30 s after stable), `checkForUpdate()`, then polls until every URL of every prefetch group of the deployed
  `ngsw.json` (fetched with `ngsw-bypass`) is in `ngsw:<scope>:<hash>:assets:<group>:cache`, where `<hash>` is
  Angular's `hashManifest` (`angularManifestHash`), and the worker's `/ngsw/state` is not
  `EXISTING_CLIENTS_ONLY`/`SAFE_MODE`. Fails with `APP_PACK_INCOMPLETE` (`packFailure`: `STORAGE_LOW`,
  `INSTALL_FAILED` on `VERSION_INSTALLATION_FAILED` or a degraded worker once the check settled, `TIMEOUT` after
  180 s, `UNREACHABLE`). Success records `OfflinePackStatus` (state, buildId, manifest hash, persisted, last
  checked, last updated) device-wide in `OfflinePackStatusStorage` (`intelibill.offlineSales.offlinePack.v1`). Any
  failure after the pack step calls `release()`: flag back to `off` unless another shop still needs it. Without a
  service worker (`SwUpdate.isEnabled` false: development builds) the step is skipped and enabling works as before.
- **Disabling** the last enabled shop (shell toggle) calls `release()`: flag `off`, status cleared, update check.
  The pack itself goes when the worker next starts with no tab on the full version (Angular cleans caches only on
  worker start).
- **Spike B caveats and how they are covered.** (a) An open tab stays on the version it loaded until it activates
  another: after a lite/full switch of the same `buildId` the page calls `activateUpdate()` (same files, no
  reload); a different build is offered, never activated under the user. When enabling installs the pack of a
  newer build than the tab loaded (a deploy came first), the tab's own lazy chunks are not in that pack: enabling
  waits for the worker's check to complete (Angular announces `VERSION_READY` before it answers the check), then
  succeeds with `reloadRequired` (`OfflinePackService.reloadRequired`, also on the enablement result). The shell's
  update notice then says `shell.appUpdate.offlineNeedsUpdate` and Manage shop shows
  `offlineSalesDevice.pack.needsUpdate`; "Update now" applies it through `prepareToLeave()` as usual. Angular only tells tabs it has assigned a
  version (a tab that loaded before the worker existed is assigned by its next app-file request). (b) After a
  failed install the worker serves unseen tabs from the network until it restarts: `VERSION_INSTALLATION_FAILED`
  or a degraded `/ngsw/state` is never reported as a working pack (enable fails; on an enabled device the status
  becomes `incomplete`). (c) Full -> lite does not delete the pack at once: the device stops relying on it
  immediately, the caches go on a later worker start. (d) A worker's very first install is not all-or-nothing:
  `VERSION_READY` is never the proof; the cache lookup is.
- **Periodic update** (`OfflinePackUpdateService`): `checkForUpdate()` at start, every 30 minutes while the tab is
  visible and the API reachable, on `online` and when the tab becomes visible; one check at a time (60 s cap). The
  `online` and visibility triggers are skipped within `UPDATE_TRIGGER_MIN_GAP_MS` (5 min) of the last cycle on the
  device (start, timer and explicit requests are not). One tab at a time runs a cycle:
  `RefreshCoordinator.runExclusiveTask('offline-pack-update')` (Web Locks, localStorage lease fallback, the same
  mechanism as token renewal under its own names); the cycle's start time and the snapshot back-off live in
  localStorage `intelibill.offlineSales.offlinePackCycle.v1`, so a tab that waited re-checks the gap under the lock. A
  `VERSION_READY` of a different build shows the shell's `shell.appUpdate.*` notice; "Update now" runs
  `ShopContextService.prepareToLeave()` (refuses with `shell.appUpdate.busy` while a write is in flight or a draft
  cannot be saved), then `activateUpdate()` and a reload. Never reloads on its own; the next app start uses the new
  version anyway. `SwUpdate.unrecoverable` shows "reload while online". On an enabled device the same cycle
  re-verifies the pack (`refreshStatus`; `incomplete` shows as an amber shell toggle and "Enabled — offline files
  incomplete" in Manage shop). The page fetches the deployed manifest apart from the worker's check, so when that
  build's files are missing, `refreshStatus` judges the version the worker serves instead: its latest version from
  Angular's control table (`ngsw:<scope>:db:control`, `/latest` + `/manifests`; pinned by
  `offline-pack-worker.spec.ts`). If that is a full manifest, every prefetched file is cached and the worker is not
  degraded, the status stays `ready` with that build and the new one is pending for a later check; otherwise
  `incomplete`. The cycle also refreshes the active shop's snapshot once older than `SNAPSHOT_REFRESH_AGE_MS`
  (6 h; offline billing refuses one older than 48 h). A refresh that fails (throws or yields no newer complete
  snapshot) waits `SNAPSHOT_RETRY_BASE_MS` (5 min), doubling per failure in a row up to `SNAPSHOT_RETRY_MAX_MS`
  (2 h), per shop; a success clears it. Invoice leases are not touched.
- **Device settings UI.** Manage shop → offline step lists "Offline files" (ready/incomplete), version (first 8 of
  `buildId`), last checked, last updated, and warns when the browser did not grant persistent storage (Safari may
  still evict an unused site's storage; the pack is re-verified on each online start).
- **Proof.** `tests/ui-audit/release/offline-pack.spec.ts` against the production build: a fresh device with
  offline off fetches only `ngsw-lite.json`, holds no asset cache and is served no chunk its page did not load;
  enabling from the shell downloads and verifies the full pack (no `/api`/`/hubs` URL in any cache) and
  `/sales/new` then reloads with the network cut, served wholly from the pack; an interrupted download refuses
  enabling with the new message and flag `off`; a later deployment is detected by a check, offered, and applied
  through the control; a device with a pre-flag pack keeps it through the worker upgrade and the app's
  reconciliation. Not automated: an offline invoice print from the pack, cart preservation across "Update now"
  (covered by `prepareToLeave` unit tests), low storage and Safari eviction in a real browser.

## Quantity Input

- **One module.** `shared/quantity/` holds the units catalog (`quantity-units.ts`, mirrors
  `tests/contracts/quantity-units-v1.json`), the parse/format helpers (`quantity-input.ts`: locale-aware
  `parseQuantityInput`, `quantityStep`, `fitsQuantityScale`, `normalizeQuantity`) and
  `app-quantity-field`, used by the batch picker and the cart. A field shows the unit beside the input
  and its error under it with `role="alert"`; `1,5` parses in locales that use a decimal comma, while
  `NaN`, `Infinity`, `1e3`, empty, `0` and negatives are refused.
- **`setQuantity` never rounds.** `SaleCartStateService.setQuantity(key, qty)` sets an exact quantity. A
  value with more decimals than the line's `quantityScale` or above the batch stock is refused, the line
  keeps its previous quantity and the cart reports why. The plus and minus buttons step by
  `quantityStep(scale)` through the same method, with float sums normalized to 3 places.
- **Drafts carry the unit.** Cart lines and their IndexedDB drafts (keyed by user and shop) store `uom`,
  `quantityScale` and `documentUnit`. An offline snapshot row without `quantityScale` falls back to scale 0
  and `NOS`, so an old snapshot sells whole units only.
- **Errors.** Server answers are matched with the problem-code helper (`shared/utils/problem-code.util.ts`).
  `features/sales/utils/sale-quantity-error.ts` maps `Sale.` and `SaleReturn.QuantityPrecisionExceeded`;
  `features/inventory/state/inventory.effects.ts` maps `Item.UnitChangeWithHistory` and `Item.QuantityScale*`; the
  stock count and adjustment pages map `Inventory.QuantityPrecisionExceeded` to `inventory.quantityPrecisionExceeded`.
  A cart refusal for a too-precise quantity names the line's unit and allowed decimals (the server's own refusal
  does too when exactly one cart line is over its unit's precision; otherwise the generic text stays).
- **Stock count and adjustment.** `InventoryBatchDto` carries the item's `uom` and `quantityScale`. Both forms
  take up to 3 decimals, refuse an entry finer than the item's unit before submit
  (`shared/quantity/quantity-messages.ts` names the unit and the allowed decimals) and preview the result
  unrounded.
- **Item form.** Add and edit item overlays pick a unit and a precision. A catalog unit fixes the
  precision; a custom name offers a 0 to 3 decimals select (changing back from a catalog label restores the
  custom precision the item had, whole numbers by default).
- **Returns.** The return form allows `max(item scale, scale of the sold quantity)` decimals per line. A typed
  quantity above the returnable amount is kept and refused by the form's validation, never clamped.
- **Mocked UI proof.** The fractional-sale flow runs against mocked APIs in
  `tests/ui-audit/mock/new-sale-fractional-quantity.spec.ts`. Run it alone from `src/frontend/intelibill` with
  `bun x playwright test --config playwright.config.ts tests/ui-audit/mock/new-sale-fractional-quantity.spec.ts`
  (`audit:ui:mocked` ignores a file argument).

## Key Patterns

- **Standalone components** — no NgModules; all imports declared per component
- **Feature-first layout** — each feature owns its routes, state, and components under `features/<name>/`
- **Interceptor chain** — auth token injection and loading tracking are cross-cutting; wired in `app.config.ts`
- **i18n via Transloco** — translation files loaded over HTTP; language constants in `core/i18n/language.constants.ts`
- **Offline-first POS** — product catalog, sales cart, and inventory drafts persisted in IndexedDB for offline resilience

## Test Structure

| Suite | Path | Command |
|---|---|---|
| Unit specs | `src/**/*.spec.ts`, colocated with the code (Vitest + Angular test utilities) | `bun run test --watch=false` or `bun run test --run <path-fragment>` |
| Build script specs | `scripts/tests/` | run with the unit specs |
| UI audit (mocked) | `tests/ui-audit/mock/`, `print/`, `login-page.spec.ts` (Playwright, `playwright.config.ts`) | `bun run audit:ui:mocked` |
| UI audit (release build) | `tests/ui-audit/release/` | `bun run build && bun run audit:ui:release` |
| UI audit (live / onboarding) | `tests/ui-audit/live/`, `tests/ui-audit/onboarding/` | `bun run audit:ui:live`, `bun run audit:ui:onboarding` |
| Style audits | `scripts/audit-unused-styles.mjs`, `scripts/audit-duplicate-styles.mjs` | `bun run audit:styles`, `bun run audit:styles:duplicates` |

## Workspace Files

- `angular.json` — project (`INVENTORY`) build/test targets
- `package.json` — scripts (`start`, `build`, `build:worker`, `build:server`, `serve`, `test`, `audit:*`)
- `ngsw-config.json` — PWA service worker config
- `playwright.config.ts` — mocked UI audit configuration
- Repo-root `package.json` and `bun.lock` — Bun workspace definition and the single lockfile

## Recorded-cost Trading and Operating Figures

The P&L page and export use API economics version2: net sales excluding tax, COGS, independent
stock loss, gross trading profit, classified operating expenses/profit, gross margin and markup.
Zero is displayed as zero; null is translated as Not available with the operating-profit status.
Filtered activity suppresses whole-shop operating totals. Unclassified expense count/amount are
labeled period-wide and link to Expenses; service/return review and recorded-cost limitations stay
visible. Returned-goods wastage is labeled already included in COGS. Dashboard consumes the same
summary and calls its card gross trading profit; recorded-expense/outflow charts keep their cash
activity meaning. These pages do not describe audited or after-income-tax business profit.

Expense record/correction overlays require an explicit choice to assert Operating or Capital/other
excluded; the default is Unclassified. Supplier settlements show read-only source-provenance text.
Their corrections omit a new treatment and inherit the immutable backend treatment.

Successful checkout previews show net revenue, recorded cost and trading profit; rejected online
previews retain server net/cost/loss descriptions and clear earlier successful economics through
the existing request identity/shop epoch handling. Percentage ceilings are floored to two places.
Offline finalization refreshes usable snapshot costs and evaluates the unchanged v1 frozen output
with scaled bigint arithmetic before consuming an invoice number, saving a queue entry or reducing
shadow stock. Below-cost new issuance returns `BELOW_RECORDED_COST` with translated instructions
to reduce discount or finish online. V1 proportional allocation can breach one line where online
capped redistribution would succeed; this refusal never silently changes the frozen arithmetic.
Already-issued v1 invoices replay their original wire amounts/hash and post with a pricing review
case when below recorded cost; current-versus-frozen cost differences are provenance warnings.

Discount ceilings use the same scaled bigint quantity/cost midpoint rounding as offline issuance,
including remaining sale-level capacity and percentage flooring; binary `toFixed` products cannot
advertise an unsafe paise. The dashboard comparison falls back to a legacy growth value only when
the new field is absent. An explicitly null version2 comparison stays unavailable.

## Expense List Query and Refresh

Expenses keep one canonical `{search,status,page,pageSize}` query in NgRx, defaulting
to all/page 1/20. Search/status changes preserve other filters and page size, reset
to page 1, and request server-filtered rows. Pagination uses the matching server
count; rows retain server ordering. Each load has a fresh request ID, `switchMap`
cancels superseded loads, and reducers ignore success/failure from another ID.
The existing shop epoch/interceptor remains authoritative; scope reset clears the
query/results/ID and `scopeChanged` also cancels pending list work, including page
recovery. Filters remain usable while loading; old results and summaries are hidden.
A list failure stays separate from a successful empty result and mutation feedback.

Record/correction overlays refresh the current query after success. An out-of-range
response is never installed: a fresh request selects `max(1, ceil(totalCount/pageSize))`
with the same search/status/page size. Page 1 with no matches publishes normally.
Matching expenses counts the dataset; active amount, active/voided counts, and rows
explicitly describe this page in all nine locales. Active amount continues excluding
voided loaded rows and does not redefine accounting profit.


## Purchase Receiving Lots and Recovery

Both `/inventory/purchase-orders` and its detail route open the production receiving dialog.
A PO line may have several physical lot rows, each with a stable client UUID. Grouped remaining
quantity and duplicate item/trimmed batch validation apply across rows; PO quantities remain
whole units. Receipt history renders one row per immutable receipt line with batch navigation,
original quantity/cost and stock-movement source IDs. Batch labels remain current batch metadata.

`ReceivingDraftService` stores one IndexedDB record in `intelibill-purchase-receiving` keyed by
`[userId, shopId, purchaseOrderId]`. Editable fields and the exact pending request are claimed in
one transaction; dispatch waits for transaction completion. Storage failure prevents sending.
Revisions reject stale writers, and another tab cannot overwrite a pending/confirmed operation.
Rows bind directly to their FormGroup so replacing/rehydrating the array cannot leave rendered
inputs writing detached controls. PO refreshes update availability without rebuilding active input.

Definitive rejection preserves editable values and maps row errors back to stable client identity.
Sending restored after reload becomes unknown. Transport loss, 429/5xx, stale scope, payload
mismatch, lookup errors/misses and denied recovery remain frozen and retain the same operation ID,
client IDs and serialized payload. Check performs read-only operation lookup; Retry sends only the
saved request. A miss never permits a fresh operation. Confirmation checks key and target, writes
a confirmed tombstone plus immutable operation proof before cleanup, and refreshes live PO state
because the replay response may contain an older PO snapshot.

Receiving uses `<ib-dialog>` (`@intelibill/ui`) with controlled close and Escape interception: header close, Cancel, backdrop dismissal and Escape all route through `hide()`, which awaits the same async flush before closing (and stays blocked while `busy`). A failed closing flush keeps the dialog and unsaved fields visible/editable; restoring storage permits safe close and reopen. The dialog preserves the labelled title and translated close name.

Receiving flushes on close/leave, detaches under its captured owner on scope transition, uses
`beginMutation()` and `REQUEST_SCOPE`, and correlates outcomes by owner + epoch + PO + operation.
An unrelated or late response cannot close or clear the active draft. Received and Closed orders
retain a Recover receipt entry point even when no quantity remains. Returning to the original
owner/shop restores pending work. Failed cleanup retains confirmed proof; it never resurrects an
editable receipt. Do not delete these records or operation receipts during rollback. Rollout order
is additive migration, replay-capable API, then web. Mobile and supplier-return UI are outside scope.

Release coverage uses the built Angular app, real IndexedDB and deterministic API fixtures in
`tests/ui-audit/release/purchase-receiving.spec.ts`. Fixture ledger counts establish UI behavior;
`PurchaseOrdersControllerTests` against real PostgreSQL establishes atomic posting, replay and
sale/cost-correction lineage. Build and run `bun run audit:ui:release` to exercise receiving and the
existing protected-cache-isolation release scenarios together.

## Supplier Returns and Receipt Lots

`features/supplier-returns` provides `/purchase-receipts/:receiptValueId`, `/supplier-returns/:returnId` and `/supplier-returns` history inside `ShellComponent` (`shell.routes.ts`) so the app navigation stays visible while printing suppresses shell chrome. Inventory batch rows expose the real receipt-value ID; same-supplier selected batches open a multi-lot editor. PO receipt history links actual receipt lots and an entire group action, showing historical received and net retained separately. Supplier detail links pending/accepted history independently of ledger entries; accepted credit ledger rows link the same return detail. Owner controls accept supplier credit and reverse eligible receipt lots/groups; Managers can only ship pending returns.

Every mutation uses captured ScopeOwner plus scopedRequestContext. `SupplierReturnDraftService` owns a separate IndexedDB database, with owner/action/target identity, revision claims, exact frozen payload and operation-specific confirmation evidence. Storage commits before HTTP. Lost responses/reload freeze editing; lookup404 preserves uncertainty and retries only the same key/payload. Initial definitive validation retains editable fields; any later error after uncertainty preserves the frozen operation. Two tabs cannot regenerate the operation or resurrect it after another tab confirms and cleans its draft. The page serializes blur saves before prepare and checks its captured shop epoch before applying answers.

Receipt detail shows available/returnable stock, original receiving, net retained purchases, net payable, allocated payments and resulting supplier credit separately. A supplier credit is not a refund; existing allocations stay recorded. The print component uses the returned frozen snapshot, labels shipment and acceptance dates distinctly and displays the commercial-not-GST disclaimer. All supported locales contain the feature copy. Production release tests exercise pending shipment/acceptance/paid credit/print, uncertain reload/404 exact retry, two-tab confirmation, narrow Manager controls and grouped Owner reversal, alongside the existing protected service worker audit.

Supplier history loads further pages with the same supplier/status and captured shop, so older pending approvals remain reachable. Return detail links each actual source receipt lot; print shows the frozen lot number (or historical receipt ID fallback), separately from optional user source reference. Monetary inputs validate canonical integer paise rather than multiplied binary equality. Committed supplier shipments and receipt reversals publish `InventoryStockChanged` through the existing authorized ShopUpdated channel; a successful operation replay may safely re-emit this idempotent refresh, while rolled-back operations publish nothing.

## Sale Cancellation and Recovery

Sale detail provides an Owner/Manager preview and cancellation dialog using `/api/sales/{id}/cancellation-preview` and `/cancellations`. It shows all eligibility reasons, independent posting-disabled state and exact original due/cash/external/credit obligations. Amounts are read-only. Goods recovery and positive cash-paid-back confirmation are separate and initially false; zero cash needs no cash confirmation. Policy `receipt-cash-due/1` supports only same-open-month online Unregistered zero-tax goods receipts; refusal copy does not claim an external refund or credit restoration occurred. Staff have no preview/mutation action.

`SaleCancellationDraftService` stores owner user+shop+sale identity, revision, exact operation payload/key and confirmation evidence in IndexedDB before dispatch. Revision claims and confirmed tombstones prevent two tabs replacing an operation or resurrecting it after confirmation. Storage failures prevent sending. Reload, transport loss, lookup404, 429/5xx, stale scope and later refusal after uncertainty retain the frozen payload/key. Read-only Check uses `/api/financial-operations/sale-cancellation/{key}`; Retry resends exactly the stored command. A lookup miss never authorizes a fresh key. Scope-bound requests and owner/epoch checks keep late responses from clearing another shop's draft or updating its views.

Sale detail/history/latest dashboard rows retain original invoice amounts and expose Cancelled status/reference/date. Paid/partially-paid/refunded filters exclude cancelled sales; cancellation summary values remain distinct from returns. Customer statements label cancellation credit separately and retain issue-time due alongside current outstanding. P&L uses a distinct `saleCancellation` row, original date/reference and dated negative revenue/cost, without return/wastage counts. After confirmed posting, active originating-scope data is refreshed.

Both A4 and thermal printing retain the original frozen receipt and issue-time paid/due fields, adding a separate Cancelled banner and frozen cancellation record with seller/buyer, goods/UQC, dates, reason and exact due/cash settlement. The reference states “Commercial cancellation record — not a GST credit note.” Positive cash adds “Cash refund is recorded from the operator's confirmation.” Current master-data edits do not rewrite the reference. Device-only queued invoices have no cancellation action; existing offline invoice calculation/document contracts remain unchanged.

Rollout requires `20261107201224_AddSaleCancellations`, all cancellation-aware API pods/readers, then web before an approved pilot is enabled through both default-disabled gates. See `docs/sale-cancellation-rollout.md`. Retain IndexedDB operations, server facts, replay and terminal mutation guards during rollback; disable new writes. Production release acceptance includes rendered dialog and A4/thermal inspection plus storage failure, reload404, exact retry, two-tab tombstone, unknown-then-refusal and shop transition scenarios in the UI audit.

## Till Sessions and Counted Close

Manage shop's first step includes the Tills & day close settings card next to the other shop policies. It separates deployment-unavailable, disabled and enabled states; only the active selected shop's Owner gets a reasoned, acknowledged enable/disable flow. Readiness counts explain disable blockers, managers see read-only status and history stays reachable. PUT is owner/scope/epoch bound and waits for the authoritative response; unknown outcomes preserve the exact request and an old-version GET cannot clear uncertainty. Refreshing a newer version and cross-tab setting notifications invalidate till capability/selection and durable offline verification. Older in-flight capability responses cannot restore the previous selection.

`/tills` offers explicit opening float/cashier, same-day session selection, source history, signed manual cash transfers, counted close and manager variance review. `/tills/sessions/:id/print` reads the saved close snapshot: original business date/cashier/till, actual close timestamp, included boundary, expected/count/variance and separate late supplements. Recorded UPI/card/bank/cheque labels describe operator evidence. Late records are excluded from counted cash; review acknowledges the frozen close without balancing it. Overdue drawers block trading; managers explicitly finalize on the original open period with a reason. Handover closes then opens the physical till for its next cashier.

Reusable till/evidence controls cover checkout, customer/supplier payment, payment reversal, expense/correction, return/void and cancellation. The request freezes session, override, known tender or no-movement disposition and operation key before any await. Independent expense/correction and return/void use their new keyed lookup contracts; payment reversal recovers by exact same-key retry on its original endpoint, with no generic lookup slug; return operations recover the saved return/sale identity even though ordinary return POST returns current sale detail and void returns204. Use API-projected parent sale/payment/expense IDs for navigation; polymorphic source IDs may identify returns/cancellations, not sales. Staff source rows deliberately have no parent financial links.

For new till-aware requests, `TillActionRunner` and `FinancialActionDraftStore` retain durable user/shop/action/target drafts, revision CAS, frozen sending/unknown requests and confirmation proofs before HTTP. Cancellation retains its separate namespace/store over the shared core. Existing customer/supplier outer payment keys are adopted unchanged, and exact completion proof settles the matching outer intent. Unknown timeout, stale scope, reload/tab race and lookup404 preserve the same key and payload; persistence failure sends zero requests. Released pre-Till frozen localStorage payment intents retain their original K1 request and same-key recovery even with IndexedDB unavailable; the current till selection never decorates that historical request. A selected different till never rewrites a pending action. Captured scope epoch is checked after persistence, capability and cached-proof awaits, including A→B→A. Detached completion cannot dispatch success or clean up the new scope's intent; explicit current-epoch recovery may consume its retained proof without another POST.

Offline start requires previously verified enabled capability and an own open same-day session. Queue/snapshot freezes till session, cashier, business date and actual tender; offline opening/closing is unavailable. Pending invoice warnings help the count but are not a server safety dependency. TillReview displays bounded ordinary RetryHistoricalLease only for structurally complete new context, plus explicit manager reconciliation when needed. Recorded/Unknown evidence and purpose labels are localized in all eight supported locales. Gate-off preserves pending recovery and saved read/print/replay access while refusing new supplied-evidence writes. Mixed tender remains unavailable. See [Till rollout](../../../../docs/till-sessions-rollout.md) for API contracts, migration order and limitations.

## Expiry Policy, Checkout and Quarantine

Owner settings and item editor expose reasoned default/override/inherit policy changes through `/api/expiry-policies`; readiness clears/refetches on revision change and cannot display old-catalog totals. Inventory/picker show expiry, physical/quarantine/available quantities and localized text; diagnostic blocked lots remain unselectable. FEFO, preview/final post and shop-local midnight reevaluation share date semantics. Live Owner/Manager warning approval binds summed lot quantity/xmin/policy/catalog and reason; editing/stale previews invalidate unsubmitted bindings. Staff needs the manager's own online session.

Checkout intents and Owner Release/Dispose drafts persist exact owner/shop/action/key/payload through IndexedDB revision claims before HTTP. Reload, scope changes and unknown404 never authorize a new key or mutate a submitted payload. History preserves root source dates/causes separately from current corrected dates. Fully held missing-date roots may release only after audited correction/current policy evaluation; originally expired roots remain refused. The backend rechecks all authority and facts. Existing till selectors and settlements are preserved.

Completed schema4 catalogs alone activate trusted expiry inputs; explicit nullable dates, effective policy, shop zone, catalog and server evidence IDs remain frozen in issued queues. Offline warning approval is unavailable. Future-use caches refresh when connected; disconnected devices cannot learn remote policy edits instantly, and unsupported historical authority becomes `ExpiryReview=14`. Legacy issued readers, invoice-v2/arithmetic-v1/hash contracts and pending envelopes remain unchanged. Reconciliation offers only supported evidence-backed actions; reason alone cannot override expiry. All nine shipped locales have text/accessibility states. See [expiry rollout](../../../../docs/expiry-aware-selling-rollout.md) for migration/deployment/recovery and recorded-cost limits.


## Bounded Party Directories and Selector Identity

Online customer/supplier management reads `GET /api/{customers|suppliers}/directory` with remote
search/status/page state, not full arrays. Search is debounced250ms, resets page1 and applies only
the latest request; the API caps pages at100 (default20). NgRx retains filtered `totalCount` and
shop-wide `summary` separately, so cards never describe only the visible page. Tables use remote
paging without a second local slice/filter. Mutations refresh the current query and summary;
removing the last item corrects to the last valid page once. Supplier management excludes system
parties explicitly. A confirmed recovery lookup refreshes separately from ordinary payment success.

POS, stock intake and purchase-order selectors own independent bounded searches. A selected party
is retained as an ID/object independent of suggestion pages, and duplicate names remain distinct.
Restored IDs and deep links use the scoped `/api/customers/{id}` or `/api/suppliers/{id}` routes.
User edits to a selected name clear that identity; incoming suggestions alone never substitute it.
Intake supplier edits cancel pending restoration; purchase-order restoration patches only a
still-owned supplier control, preserving intervening notes/date/reference edits. Query requests
retain existing shop-epoch protection and dispose subscriptions on scope/component changes.

Offline POS searches its owned local snapshot and performs no directory/by-ID calls. The actual
debounced fetch boundary rechecks offline state, and entering offline mode cancels pending online
search/restoration. Offline envelopes, lease/till facts and durable payment payloads/operation keys
remain unchanged, including released localStorage recovery with IndexedDB unavailable.

The batch product autocomplete cancels its own pending widget search timeout and clears loading
when explicit search/picker opening closes suggestions; a late completion while the picker is open
also clears loading. This prevents an empty overlay reopening after the picker closes. The release
audit checks actual popup closure and scans full pages at a normalized viewport, keeping all axe
rules. Customer/supplier workflows retain keyboard names, loading/error/empty states and all nine
locales. Deploy the new API before/with this client; legacy array routes remain available only for
compatibility. See [bounded reads verification](../../../../docs/bounded-reads-verification.md) for limits, local
measurements, regression evidence and remaining limitations.

## Licence Notices and Billing Navigation

- **Role-correct notices**: `LicenseNoticeComponent` (`OnPush`) renders operational shop guidance in
  `ShellComponent` (without commercial or financial fields) and commercial account notices on
  `SubscriptionStatusPageComponent` via separate DTOs (`LicenseNoticeService`). Scope, active-shop, account
  and session transitions clear notices, cancel bounded server-relative revalidation timers and discard late
  replies; protected `/api` calls remain uncached by the service worker.
- **Billing entry, guided hub, and authority coordination**: `ShellMenuService` exposes a single **Store → Subscription** entry (`/billing`, `SubscriptionHubPageComponent` + `SubscriptionHubStore`) rather than splitting Shop access status and profile-menu Billing accounts (`/billing/status` remains mounted for direct links and release specs). Shop owners (or users without an active shop) follow four ordered step tabs — **Billing account**, **Shop permission**, **Trial & plans**, and **Status & bills** (including a code-verified "What happens next" timeline and collapsed technical/closure accordion) — while non-owner staff see only operational shop access status without issuing any `/api/billing/**` requests or displaying commercial pricing. Plan cards in **Trial & plans** pass `?plan=&period=&auto=1` into `CheckoutPageComponent`, which pre-fills selections, auto-creates single-shop/single-renewal quotes (`checkout-prefill.util.ts`), replaces stale unaccepted or already-verified drafts on explicit plan clicks, and offers a primary **Done · View subscription** button returning to `/billing?tab=status`. Billing deadlines format exact zoned instants via `@intelibill/ui`'s `ib-zoned-instant`. Sibling account panels (`PaymentConfirmationLinksComponent`, `BillingDocumentLinksComponent`) share `BillingAccountAuthority` so an account-wide `403` clears private rows and fences late responses across both panels.
- **Flicker-free live billing reads**: active billing views share an authenticated SignalR stream for their current account and refresh silently in place on SignalR/focus/visibility updates without blanking already-rendered state.
- **Billing history and shared coverage**: the merchant order picker opens a scoped page of recent orders
  with an optional filter and cursor. It passes the selected canonical ID to the existing checkout
  route. Order, confirmation and refund references are display fields. Affiliation starts from the
  actor's current owner shop list or a purpose-specific link from a shop owner. Account links carry
  a proposed destination through billing status to coverage transfer. Canonical targets remain subject
  to the current affiliation and named owner consents. Frozen drafts keep the original target and any
  visible label recorded with it. Billing roster names belong to the selected account and a member
  edits only their own name. The auth guard keeps the two coverage share routes in the same tab
  through sign-in or enrollment. It validates the share path on save and again before navigation.
- **Live billing reads**: active billing views share an authenticated SignalR stream for their current account.
  The account list, invitation inboxes, coverage-link chooser and standalone catalogue can watch without choosing an account.
  The stream carries opaque change stamps
  and rechecks account authority. An update or reconnection refreshes the current view through its scoped
  API and reuses active filters and pagination. Checkout preserves accepted snapshots and open payment
  windows. Refunds preserve unsent inputs and recalculate eligibility against the updated receipt.


## Shop registration directory

The shop switcher refreshes `GET /api/shops/me` on open. Shop choices carry their canonical ID, city and stable reference. An Owner also sees the source-side Pending or Acknowledged state for the current registration revision.

Operational views use recorded sale, receipt, batch and till facts for their primary labels. Underlying links continue to identify the original record. A historical till close uses its recorded names and business date. The owner reopening control reads the current shop’s active closures and submits the chosen closure with explicit consent. Changing shop or signed-in owner discards its choices and receipt.

## HSN and GST Rate Lookup

`POST /api/hsn/lookup` answers `{ suggestions: [{ hsnCode, gstRate }] }` (`HsnLookupResult` / `HsnSuggestion` in `features/inventory/services/inventory.models.ts`): every HSN code the product name is plausibly classified under, each with its total GST rate as a number, most likely first. A code repeats when its rate depends on a condition, so a suggestion is always a pair and the two values are never offered separately.

| Screen | Trigger | One result | Several results | No result or lookup failure |
|---|---|---|---|---|
| Add product (`add-product-overlay`) | name blur, name or barcode picked from the catalogue | fills the HSN and tax fields the user has not edited | caches choices and displays them while the HSN input has focus | fields unchanged, nothing shown |
| Add service, edit service (`features/services`) | name blur | same | same | same |
| Batch entry row (`batch-row-form-state.service`, `batch-hsn-picker-dialog`) | item name blur, **Change** | applies the pair to the row | opens the inline picker card with the first pair filled in; its two inputs offer the distinct codes and distinct rates and still accept typed values, because this card is the only place to enter an HSN on that page | row unchanged |
| Receive purchase order (`receive-purchase-order-dialog`) | per line | fills the tax rate | fills the tax rate only when every suggestion carries the same rate | tax rate unchanged |

The three overlay forms share two pieces, both under `features/inventory`:

- `HsnSuggestionLookupService` (`services/hsn-suggestion-lookup.service.ts`) is provided on each form component. `lookup(name)` resolves with the only pair when there is exactly one; with several it publishes them on `choices`. It ignores names shorter than three characters, drops an answer that arrives after the name changed, and does not ask again while the name is unchanged: the name field loses focus when the popup takes it and on every later tab through the form, and a repeated lookup would reopen the popup each time. A failed lookup is forgotten so the same name can be tried again.
- `HsnSuggestionPopupComponent` (`components/hsn-suggestion-popup/`) takes `[anchor]` (the HSN input) and `[suggestions]`, and opens when a new array holds more than one pair. It is a `BrnPopover` attached to the field, styled with the shared `ib-popover-pane` and `ib-autocomplete__panel` / `ib-autocomplete__item` classes (the same overlay `IbAutocompleteComponent` uses), so it adds no styles.
  - **Semantics:** `role="listbox"` with a translated `aria-label`; each row is `role="option"` with `aria-selected`; `aria-activedescendant` on the listbox names the highlighted row in the service forms. In Add New Product the HSN combobox holds focus and exposes the active descendant on the input.
  - **Keys:** Up and Down move the highlight and wrap, Home and End jump, Enter emits `selected` with the highlighted pair, Escape dismisses the list. In Add New Product, Tab moves to the next field and blurring HSN hides the list. In service forms Tab dismisses the list. Handled keys stop there: Enter must not submit the form behind the popup and Escape must not close the dialog that holds it. A click on a row selects it; a click outside dismisses.
  - **Focus:** in the service forms, opening scrolls the field into view, remembers the focused element and focuses the listbox with the first row highlighted. Closing returns focus to that element, or to the HSN field when nothing in the form had it.
  - `selected` fills both fields (`fillFromPickedHsnSuggestion`); a single result fills only untouched fields (`fillUntouchedFromHsnSuggestion`).

Tests: `hsn-suggestion-popup.component.spec.ts`, `hsn-suggestion-lookup.service.spec.ts`, the overlay specs, and `tests/ui-audit/mock/inventory-hsn-suggestions.spec.ts`, which drives the popup in Chromium inside the Add product dialog (keyboard selection, Escape, click, single result, no result, placement under the field).
