# Merchant Web Architecture

Scope: the merchant web app in `src/frontend/intelibill/` only. Other projects are linked, not described:
[merchant API](../../../backend/intelibill/architecture_doc/architecture.md) and
[shared web packages](../../shared/architecture_doc/architecture.md).
Coding conventions are in [patterns.md](patterns.md); commands and configuration in the [README](../README.md).

## Purpose

The merchant web app is the browser client of the merchant API for shop owners, managers and staff. It is a
client-rendered Angular PWA that owns no data of record. It owns:

- the signed-in session of each browser tab and the shop that tab works in;
- presenting what the merchant API returns, and sending what the user decides;
- browser-persisted state required to sell while offline and recover writes whose responses were lost.

Boundaries:

- Every authority decision is the server's; a hidden control is not a permission.
- Its only server is the merchant API (subscription and billing flows included, never licensing directly).
- Offline sales are the sole local decision, strictly within limits signed by the server in advance.

## Components

| Component | Responsibility |
|---|---|
| Web server | Serves built files and proxies `/api` and `/hubs` to the merchant API on the page's origin. |
| Shell | Signed-in layout, navigation, topbar notification center, and lazy feature routes. |
| Features | Lazy feature areas (routes, NgRx or service state, and pages). |
| Session and shop context | Sign-in, token renewal, and the tab's active user and shop epoch. |
| Browser storage | Owner-keyed drafts, pending writes, and offline sales state in IndexedDB and `localStorage`. |
| Service worker | Wrapped offline asset pack and protected-API cache bypass. |

## Surfaces

| Surface | Access |
|---|---|
| Sign-in, enrolment, password reset, invitation acceptance | Public |
| Application shell and feature routes | Signed in; capability and role gates apply per route. |
| Printouts of issued documents | Signed in standalone routes outside the shell: tax invoices (`sales/:saleId/print`), statutory GST credit notes (`sales/returns/:saleReturnId/credit-note/print`), store credit vouchers (`sales/credit-notes/:code/print`), purchase return debit notes, purchase orders, and till close summaries. Offline invoices open without the API for the device and user that issued them. |

## Request pipeline

1. Feature stores or services issue requests; bearer tokens attach to merchant API requests only and renew once on `401`.
2. Responses arriving after the tab has changed user or shop epoch are discarded.
3. Refusals map problem `code` values to localized messages.
4. SignalR hubs carry invalidation notices only; active views refetch through scoped HTTP reads.

## Rules for every workflow

- **One owner per tab.** A tab works for one user in one shop epoch (`ShopContextService`). Every user or shop change
  detaches or saves the previous owner's work and clears in-memory state before installing the new session. Switching
  is refused while a mutation is in flight or a draft cannot be saved, and late responses for a prior epoch are dropped.
- **Pre-send persistence for critical writes.** Writes that move money, stock, or commercial state persist their
  idempotent operation key and exact payload in IndexedDB before sending. Nothing sends if storage fails; lost
  responses stay uncertain until checked or retried with the identical payload, and unconfirmed records are never
  evicted by cache clean-up or rollback.
- **Documents print as issued.** Printouts render exclusively from the frozen issuance snapshot, never current shop or
  party records. Statutory GST credit notes render a localized cancelled watermark when voided, while customer store
  credit prints separately as a store credit voucher.
- **Exact amounts.** Money and quantities that are compared, capped, or issued are computed in exact integer/scaled
  arithmetic, never binary floating point, and never rounded silently.

### Offline selling and client authority guards

A device sells offline only for an online-enabled shop under a pin-verified signed permit
(`IB_OFFLINE_PERMIT_PUBLIC_KEYS`), a valid invoice-number lease, and a promoted catalogue snapshot, producing
documents pinned to [`tests/contracts/offline-invoice-document-v3.json`](../../../../tests/contracts/offline-invoice-document-v3.json)
submitted only by the issuing user (server rules in
[merchant architecture](../../../backend/intelibill/architecture_doc/architecture.md#offline-selling)):

- **Exclusive Web Lock and two-guard claim/rollback.** `OfflineSaleFinalizationService` captures the tab epoch, user,
  shop, and session synchronously before the first `await` and runs under one exclusive Web Lock
  (`intelibill:offline-issuance:<shopId>`, shared with lease replacement, permit attachment, and snapshot promotion;
  missing Web Locks refuses with `INVOICE_UNAVAILABLE`). Guard 1 verifies the pinned signature, live bindings, and
  clock checkpoint before claiming a lease number in IndexedDB; Guard 2 re-verifies against the exact lease, permit
  bytes, advanced cursor, snapshot, and epoch before inserting the queue row, returning the claimed number on any
  mismatch or aborted write (a crash-interrupted claim settles with the cursor left advanced so numbers never repeat).
- **IndexedDB clock checkpoint.** Stored beside the lease (`clock::<shopId>::<deviceId>::<userId>`) and sampled inside
  one `readwrite` transaction. Established only when an authenticated bound permit verifies within 5 minutes of signed
  server time. A wall-clock drop exceeding `5,000 ms` below high-water latches `WallClockMovedBack` (and an in-document
  wall-vs-monotonic stall exceeding `5,000 ms` latches `WallClockStalled`), refusing issuance across clock restores
  and offline reloads until cleared by a fresher online verified signed permit.
- **Reconnect lease-refresh backoff and horizon gate.** Automatic reconnect refresh persists a lease-scoped backoff
  (`30 min` doubling to `12 h`) **before** requesting a reservation so reloads after lost responses cannot burn
  ranges, requests `25–200` numbers only with no unsettled claim, and for a usable sliding-horizon permit requires at
  least `24 h` of achievable deadline gain (capped by the April 1 IST fiscal boundary, refresh-token expiry, and
  same-till day end); replacement compares-and-swaps lease and permit and rebases the clock only after the candidate
  snapshot completes with later signed authority.

Undelivered offline invoices can always be exported so no device is retired with trapped sales.

## Feature client invariants

- **Dialog-scoped GSTIN lookups.** Create-shop and customer/supplier create overlays keep GSTIN lookup state in dialog
  memory so closing cancels in-flight requests, attach the opaque lookup ID only while the entered GSTIN still matches,
  and compute pending-registration retry countdowns from the server's retry deadline.
- **Subscription `PlanSwitch` drafts.** Checkout reads full period price and unused-time credit from `planSwitch` and
  balance due from `amountPaise`; when unused credit covers the new price and the API refuses the switch, checkout
  clears the create draft so the merchant keeps the existing term.
- **GSTR-2B reconciliation (`/reports/gst/gstr2b`).** Case deep links verify the detail response belongs to the
  selected month before rendering evidence or actions. Statement import derives its operation ID from shop, user,
  month, document fingerprint, and observed import version, persisting only an opaque fingerprint and pending operation
  ID so reselecting the file after a lost response recovers the operation without storing the JSON file. Booking a new
  supplier bill returns the recorded bill ID via a scope-bound in-memory handoff.
- **GSTR-3B worksheet (`/reports/gst/gstr3b`).** Worksheet reads use calendar quarter identifiers for quarterly
  filers, whereas shared prepare and external-filing commands use the quarter's first month; views default to the
  frozen filed snapshot when present.
- **Tally exports (`/reports/tally`).** Profile, ledger-mapping, and export-history state are scoped to the active shop
  epoch; settings and mappings send the profile version for optimistic concurrency, and history refreshes on
  `ShopUpdatesHub` `ExportJobCompleted` events.
- **Zero-polling notification center.** `NotificationCenterService` merges `NotificationSource` feeds, persists
  per-user, per-shop seen keys (`intelibill.notifications.seen.v1:<userId>:<shopId>`), and clears in-memory state on
  `ShopContextService.onDetach`. `ExportJobsNotificationSource` skips `Staff` sessions completely and loads once per
  owner/manager shop scope, updating strictly on optimistic `POST /api/exports/jobs` enqueues and
  `ShopUpdatesSignalRService.exportJobCompleted$` / `reconnected$` with zero polling timers.
- **Audit trail (`/audit`).** Owner-only cursor pagination merges pages by event `id` (deduplicating outbox and table
  phase overlap), keeps items sorted by `occurredAt` descending, resets on shop switch, and routes ranges outside
  `searchWindowDays` (`Audit.WindowExceeded`) to background `AuditSearch` export jobs.
- **Fail-closed GST capability and mode gates.** `canUseGstReturns` (navigation and GST return routes) and
  `salesGstMode` (`NoGst` hiding sales GST and HSN/SAC controls in checkout, catalogue, and receiving, and holding
  barcode-scan GST defaults until the profile resolves) both fail closed while loading, failed, offline, restricted, or
  absent on older API responses, re-reading on reconnect or profile commits. Item and service PATCH payloads omit
  hidden tax fields, already-queued drafts replay unchanged, and offline unregistered finalization zeroes tax and omits
  HSN/SAC under the issuance lock.
- **Tax-profile revision fencing.** Online sale submission sends `expectedTaxProfileRevision` from the active preview
  and blocks `requiresSalesGstReview` lines. On `Sale.TaxProfileChanged`, checkout refreshes shop GST context and sale
  preview, clears stale tender assumptions, retains the cart, and requires explicit cashier confirmation. Offline
  `prepareInventory` refuses unreviewed sellables (`GST_REVIEW_REQUIRED`) and pre-conversion snapshots lacking review
  eligibility (`GST_SNAPSHOT_REFRESH_REQUIRED`).

## Service worker

### Protected API Cache Isolation

An answer from `/api` or `/hubs` belongs to the user and shop that asked for it. No service worker, browser cache, or
app cache may hold one. The wrapped worker enforces this for every open tab, including tabs from older builds, so a
build without it is never deployed or rolled back to (to switch the worker off in an emergency, serve Angular's
`safety-worker.js` as `ngsw-worker.js` — never bare `ngsw-worker.js` — which deletes `ngsw:` caches while leaving queued
IndexedDB sales intact). Cache clean-up never touches stored drafts or offline sales.

### Offline Pack

Only a device with offline billing enabled downloads and retains the app's asset pack; other devices prefetch nothing
in the background. A pack reports ready only once every file is verified, and updates apply only after drafts are
saved without discarding an existing pack on storage or network failure.

The web server caches only hashed bundles for a year. Unhashed files (`index.html`, worker scripts and manifests, and
`assets/**` including translations) are served `no-cache` (`src/server-cache-policy.ts`), and the translation loader
fetches with `cache: 'no-cache'` so devices without an offline pack read updated copy after deployments.

## Shared Styles

Multi-component styles live in `@intelibill/ui` and merchant `shared/styles/ui-kit/` families delivered by
`UiKitStylesComponent` and `AuthKitStylesComponent` using `--ib-*` tokens; unlayered component styles always win over
kit layers (see [shared web architecture](../../shared/architecture_doc/architecture.md)).

- **App-isolated palette and mode.** The app provides `IB_THEME_APP_ID = 'merchant'` and eagerly starts
  `IbThemeService` so every route applies the saved palette (`intelibill.merchant.palette.v1`) and shared brightness
  mode (`intelibill.theme.v1`), syncing sibling Merchant tabs via `storage` events without affecting Provider Console.
  `src/index.html` runs `ib-theme-startup.v1.js` before bootstrap (and the offline pack prefetches it) to restore
  `data-palette`, `data-theme`, canvas colour, and `color-scheme` without flash.
- **Live charts and fixed print ink.** Open dashboard Chart.js canvases and active tooltips recolour live on palette
  or mode changes while preserving original `ib-default` series colours. Avatar identity palettes, `@media print`, and
  standalone document printouts always retain fixed light-paper ink.

## Integrations and security invariants

- **Outbound/inbound peers.** All data and commands go same-origin to the merchant API (`@intelibill/api` contracts);
  SignalR hubs carry change notices only; Razorpay checkout is the sole third-party script, loaded from one fixed URL
  for payment capture whose result the server verifies independently.
- **Tokens and HTML.** Bearer tokens go only to the merchant API (failed renewal signs the tab out); single-use link
  tokens are read from the URL fragment into tab memory and posted only to their target endpoint; no protected API
  response is cached; no untrusted HTML is rendered; offline permits are signature-checked on every use.

## Tests

Unit specs sit beside the code. Playwright suites cover mocked screens and printouts, the production build with its
service worker and IndexedDB recovery, guided onboarding against a fixture API, scoped desktop/phone palette checks,
and live smoke runs; see [README](../README.md#ui-audits).
