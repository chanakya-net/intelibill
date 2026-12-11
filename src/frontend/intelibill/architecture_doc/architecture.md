# Merchant Web Architecture

Scope: the merchant web app in `src/frontend/intelibill/` only. Other projects are linked, not described:
[merchant API](../../../backend/intelibill/architecture_doc/architecture.md),
[shared web packages](../../shared/architecture_doc/architecture.md).
Coding conventions are in [patterns.md](patterns.md); commands and configuration in the [README](../README.md).

## Purpose

The merchant web app is the browser client of the merchant API, for shop owners, managers and staff. It is a
client-rendered Angular PWA. It owns no data of record. It owns:

- the signed-in session of each browser tab and the shop that tab works in;
- presenting what the merchant API returns, and sending what the user decides;
- what a browser must keep to sell while offline and to recover a write whose answer was lost.

Boundaries:

- Every decision is the server's. The app shows the actions the server offers; a hidden control is not a
  permission.
- Its only server is the merchant API. Subscription and billing screens also go through the merchant API, never to
  licensing directly.
- An offline sale is the one thing the app decides on its own, and only within limits the server signed in advance.

## Components

| Component | Responsibility |
|---|---|
| Web server | Serves the built files and proxies `/api` and `/hubs` to the merchant API on the page's origin. |
| Shell | Signed-in layout, navigation, the neutral topbar notification center (`app-notification-bell` / `app-notification-center-panel`), and the routes of every feature. |
| Features | One area each (sales, stock, purchasing, parties, tills, reports, shops, billing, gst-returns): routes, state, pages. Shop settings hosts tax profile and GST filing profile declarations (for Regular GST shops) on the tax tab, and till sessions, TallyPrime export company settings, and expiry policy on the operations tab. The `gst-returns` feature (`reports/gst` and `reports/gst/gstr1`, NgRx slice `gstReturns`) serves owner/manager GST return period tracking, prepare/file transitions using idempotent operation keys (filed returns are terminal in phase 1), GSTR-1 / IFF section inspection, pre-export checklist (including legacy pre-v3 0% `NeedsClassReview` notices and owner outward-ledger backfill), and portal JSON / offline-tool Excel downloads. |
| Party GST profiles | Supplier add and edit share the OnPush `SupplierGstFieldsComponent` and form validation. The directory and details show GSTIN and registration type. Customer add and edit use the same customer identifier validation for GSTIN and UIN. |
| Supplier bills | The lazy Supplier Bills routes share an NgRx slice for cursor-paged history and receipt lots, details and the latest debounced tax preview. Receipt links fetch their lot IDs independently. Bill inputs are local to the entry page. Record and void freeze their exact requests in the owner-scoped financial draft store. A read-only status check or replay resolves lost answers. |
| Purchase return GST | Supplier return drafts capture separate received credit notes keyed by current original invoice. The standalone commercial debit note prints the immutable shipment snapshot. |
| Expense GST | Record and correction dialogs collect optional supplier tax details and show the calculated expense amount. The scoped expense operation keeps the GST data in the frozen source request for recovery. |
| Session and shop context | Sign-in, renewal and the tab's current user and shop. |
| Browser storage | Drafts, pending writes and the offline sales data. |
| Service worker | Offline copy of the app's own files. |

## Surfaces

| Surface | Access |
|---|---|
| Sign-in, enrolment, password reset, invitation acceptance | Public |
| The app, inside the shell | Signed in; some areas also need a role or an enabled feature. |
| Printouts of issued documents | Signed in. Standalone print routes render tax invoices (`sales/:saleId/print`), GST credit notes (`sales/returns/:saleReturnId/credit-note/print`), store credit vouchers (`sales/credit-notes/:code/print`), purchase orders and till close summaries outside the shell. An offline invoice also opens without the API, for the device and person that issued it. |

## Request pipeline

1. A page acts through its feature's store or services; components never call the API.
2. The session's bearer token is attached to merchant API requests only, and renewed once on a 401.
3. An answer for a user or shop the tab has since left is discarded.
4. A refusal is shown by its error code, in the user's language.
5. Realtime hubs carry change notices only; the screen refetches what it shows.

## Rules for every workflow

- **One owner per tab.** A tab works for one user in one shop. Every change of user or shop goes through one
  transition that saves or detaches the old owner's work and clears its data before the new owner's session is
  installed. A switch is refused while a write is in flight or a draft cannot be saved.
- **No answer crosses owners.** A request belongs to the owner it was made for. It is not sent, or its answer is
  not applied, once the tab works for someone else.
- **A write that matters is kept before it is sent.** A write that moves money or stock or commits a commercial
  step is stored in the browser, with its key and exact content, before it is sent. Nothing is sent if it cannot be
  stored. A lost answer leaves it uncertain until the server confirms it; a retry repeats it exactly, and only the
  server can say it never happened.
- **Documents print as issued.** A printout shows the document recorded when it was issued, never current shop or
  customer details. Statutory GST credit notes issued on sale returns print exclusively from their frozen snapshot at
  `sales/returns/:saleReturnId/credit-note/print` (sharing seller/buyer and tax-summary components with the A4
  invoice) and display a translated cancelled watermark when voided; customer store credit is labelled **store credit
  voucher** across all nine locales to distinguish it from a GST credit note.
- **Exact amounts.** Money and quantities that are compared, capped or issued are computed exactly, never in binary
  floating point, and are never rounded without telling the user.
- **Offline sales stay inside signed limits.** A device sells offline only for a shop enabled while online, under
  a valid permit from the merchant API and a fresh catalogue snapshot. It prices and documents a sale by the
  server's own rules (offline invoice snapshot `version: 3`, including `supplyClass` and AATO HSN length checks),
  pinned by shared contract files (`tests/contracts/offline-invoice-document-v3.json`), and the person who issued
  an invoice is the one who submits it. How the server posts them is in the
  [merchant architecture](../../../backend/intelibill/architecture_doc/architecture.md#offline-selling).
- **One language at a time, every language complete.** Every user-visible text exists in all shipped locales.

### New-shop GST setup

The create-shop overlay (for both first-shop registration and adding an additional shop) starts with GST registration.
A registered owner can look up the GSTIN through the merchant API or enter details manually. When adding an additional
shop, the overlay also displays the active source shop's licence status and blocks creation while additional-shop
access is unavailable. The lookup returns form fields and an opaque lookup ID. The form stays editable, and only passes
the ID to Create Shop while the GSTIN matches. The provider's e-invoicing indicator is informational and the owner
confirms applicability. The browser holds the lookup in dialog memory, so leaving the lookup screen or dialog cancels
its pending request. A pending registration response starts a countdown based on the server's retry delay. The form
announces that delay once to assistive technology, calculates the remaining time from the deadline and re-enables
lookup when it passes. The owner starts the next request. The merchant API stores the source snapshot when it creates
the shop.

### Customer and supplier GST setup

Both create overlays use the shared GST registration start and countdown. The party lookup request is
scoped to the current shop and only pre-fills the editable create form. The final write includes the lookup
ID while the GSTIN still matches. The split dialog banner pairs the prefill status with compact lookup
actions that wrap at narrow widths. An expired lookup can be refreshed or removed from the draft. The same
write can also request the other party role, using the reviewed details and any additional fields required
for that role. Only an owner can add a supplier, including through Add Customer.

### Subscription checkout

An active paid term can be selected for renewal or a change of plan or billing period. The merchant API determines
the start rule. For a `PlanSwitch` quote the review takes the full new period price and unused-time credit from
`planSwitch` and the balance due from `amountPaise`. Preview dates are estimates. The new full month or year starts
at fulfilment. Selecting the same plan and period keeps the renewal rules. When unused credit covers the new price,
the API refuses the switch and checkout clears the create draft so the merchant can keep using the existing term.
The switch review also explains how billing handles payments verified after quote expiry.

## Persistence

The browser is a cache and a waiting room, never the record.

- Shop data in memory is cleared on every change of owner.
- Stored drafts, pending writes and offline sales data are keyed by user and shop. A record of an unconfirmed write
  is never deleted to make room, on rollback, or by any cache clean-up.
- Work that must not run in two tabs at once is serialised across tabs.
- Undelivered offline invoices can always be exported, so no device is retired with sales on it.

## Service worker

### Protected API cache isolation

An answer from `/api` or `/hubs` belongs to the user and shop that asked for it. No service worker, browser cache or
app cache may hold one. The worker the app publishes enforces this for every open tab, including tabs of older
builds, so a build without it is never deployed or rolled back to. Clean-up of such caches never touches the app's
stored drafts or offline sales.

### Offline pack

Only a device with offline billing enabled keeps the app's files for offline use; other devices download nothing in
the background. A pack is reported ready only once every file is verified. A device never loses a pack it relies on
because of an update, a storage error or a missing setting. A new version is offered to the user and applied only
after their drafts are saved.

The web server caches only hashed bundles for a year. Files that keep their name across builds (`index.html`, the
worker files and manifests, and everything under `assets/`, including the translations) are served `no-cache`
(`src/server-cache-policy.ts`). A device without the pack has no copy of its own: its worker passes requests to the
browser cache, so the translation loader also asks with `cache: 'no-cache'` to read the new build's text after an
update.

## Shared styles, themes and palettes

Styles used by more than one component live once, in the shared UI kit, with `--ib-*` design tokens so light, dark
and print stay consistent. A component's own rule always wins over the kit.

Table-led routes allocate the space between the shell chrome and the page controls to the record viewport.
Embedded tables use bounded scroll areas. Reconciliation keeps its independent list and inspector panes on
desktop and opens the inspector in the shared dialog on narrower screens.

- **Independent Merchant palette and mode.** The app registers `IB_THEME_APP_ID` as `'merchant'` and eagerly starts
  `IbThemeService` so every route (including wildcard `/not-found`) applies the saved palette
  (`ib-default | indigo-ink | cobalt | graphite | lagoon`, persisted in `intelibill.merchant.palette.v1`) and
  brightness (`system | light | dark`, persisted in `intelibill.theme.v1`) and syncs live across same-origin tabs via
  `storage` events without leaking into Provider Console. Missing, invalid or unreadable values fall back to
  `ib-default` and `system`; write failures keep the choice in memory for the current page.
- **First paint.** `src/index.html` loads `ib-theme-startup.v1.js` before Angular starts to restore `data-palette`,
  `data-theme`, canvas colour and native `color-scheme` without flash. The offline pack prefetches the script.
- **Controls and charts.** `<ib-theme-toggle>` exposes brightness (`Light / Dark / System`) alongside a compact
  five-swatch `BrnToggleGroup` palette bar in the topbar, sidebar profile menu, phone drawer, auth pages and
  invitation page. Open dashboard Chart.js canvases recolour immediately on palette or resolved mode changes (with
  active tooltip refresh and harmonized expense series) while preserving original `ib-default` chart colours.
- **Sidebar.** Desktop and the phone drawer share the permission-filtered groups from `ShellMenuService`.
  Route changes open the active group. The desktop sidebar collapses to group icons that reopen the corresponding
  section, and both the active row and the collapsed group use the current palette's primary accent.
- **Fixed colors.** Avatar identity palettes and `@media print` / standalone document printouts keep fixed light-paper ink.

## Integrations

| Peer | Direction | Rule |
|---|---|---|
| Merchant API | Outbound, same origin | All data and commands. Contract types come from `@intelibill/api`. |
| Merchant hubs | Inbound | Change notices only. |
| Razorpay checkout | Browser script | Loaded from one fixed URL, only to take a payment. Its result is a claim the server verifies. |

## Security invariants

- The session token goes only to the merchant API. A failed renewal signs the tab out.
- No protected answer is cached anywhere in the browser.
- No third-party code is loaded except the payment checkout. No HTML from data is rendered.
- A single-use link token is read from the URL fragment, kept only for the tab, and sent only to the endpoint it is
  for.
- An offline permit is signature-checked every time it is used, not only when it is received.

## Tests

Unit specs sit beside the code. Browser suites cover screens against a mocked API, printouts, the production build
with its service worker, onboarding against a fixture API, scoped palette/mode coverage across desktop and phone, and
a smoke run against a real API. Contract files in `tests/contracts/` are shared with the merchant API. Commands are
in the [README](../README.md#ui-audits).

## GSTR-2B reconciliation

Case deep links pair a month with a case ID. The detail response must belong to the selected month before
the store displays its evidence and actions.

The lazy owner/manager route `/reports/gst/gstr2b` uses the `gstr2b` NgRx slice for summary, import history,
paged matches and cases, and case details. Scoped reads discard stale responses and reset on shop changes.
The browser sends the original JSON document text. The import operation ID includes the shop, user, month,
document fingerprint and the import version observed when submitting. The browser stores only an opaque
fingerprint and the pending operation ID until the response is confirmed. Reselecting the file after a lost
response recovers the same ID without storing the source file. Rematch and case actions use stable intent IDs. The supplier bill entry form owns bill booking
and returns the recorded bill ID via a scope-bound in-memory handoff. Saving the case action links that bill.
Filed GSTR-3B months permit review and workbook downloads.

## GSTR-3B worksheet

The lazy route `/reports/gst/gstr3b` combines the GST Returns overview's fiscal periods with a scoped `gstr3b`
NgRx slice for worksheet reads, snapshot selection, adjustment feedback and downloads. The worksheet API uses
calendar quarter identifiers, while the shared prepare and external-filing flows use the quarter's first month.
The page shows available statement sources, readiness warnings, state and recipient breakdowns, and the audited
adjustment history. An unavailable comparison is distinct from zero. Prepared and filed figures are returned
by the API with their hashes. The page opens filed figures by default when a filed snapshot exists.

## Tally exports

The lazy `reports/tally` route hosts the `features/tally` workspace for owners
and managers. The page owns its profile, mapping, export and cursor-based history
state for the active shop epoch. Owners update company settings and replace
ledger mappings using the profile version. The workspace reads bank and
expense-category names for the corresponding ledger roles. The Sales export
menu links to this route.

A tracked download records the batch and shows the counts returned with the
file. History re-downloads the stored file. Separate actions enqueue background export jobs for tracked batches,
untracked full date ranges, and opening balances; history refreshes when `ExportJobCompleted` arrives on
`ShopUpdatesHub`. The browser downloads the scoped API files and leaves voucher generation and
accounting calculations to the merchant API.

## Notification center and async exports

The shell topbar hosts a neutral, source-driven notification center (`NotificationCenterService`, `NotificationSource`,
`NotificationBellComponent`, `NotificationCenterPanelComponent`) that merges pluggable notification feeds and persists
per-user, per-shop seen keys in `localStorage` (`intelibill.notifications.seen.v1:<userId>:<shopId>`). All in-memory
notification state is cleared on `ShopContextService.onDetach`.

`ExportJobsNotificationSource` is the first notification source:

- **Role guard**: `GET /api/exports/jobs` is owner/manager only; `Staff` sessions never call it and ignore
  `ExportJobCompleted` SignalR events while keeping the neutral bell ready for future all-role notifications.
- **Push without polling**: Jobs load once per active owner/manager shop scope, optimistically prepend when any
  feature (Sales, Profit & Loss, Tally, GSTR-1, GSTR-2B, GSTR-3B, Audit Search) enqueues `POST /api/exports/jobs` with an idempotent
  `operationKey`, and refresh strictly on `ShopUpdatesSignalRService.exportJobCompleted$` or `reconnected$` (zero
  polling timers).
- **Downloads and toasts**: When a job requested by the active user completes, `IbToastService` displays a completion
  toast with a direct **Download** action (`GET /api/exports/jobs/{id}/file` through `BlobDownloadService`); failed
  jobs surface translated `ExportJob.*` error codes and offer a one-click **Retry** inside the notification center.

## Audit trail

The lazy owner-only route `/audit` (`auditGuard`, `features/audit`, NgRx slice `audit`) reads recent shop events from
`GET /api/audit/events` within the server-reported `searchWindowDays` (default 7 days) and resets automatically on
shop changes through `scopeResetMetaReducer`. Cursor pagination merges appended pages by event `id` (deduplicating
overlap between outbox and Table phases) and keeps items sorted by `occurredAt` descending. Dates outside the quick
search window (or an `Audit.WindowExceeded` refusal) guide the owner directly to the background **Search older records**
dialog, which enqueues `POST /api/exports/jobs` with `kind: 'AuditSearch'` through `ExportJobsNotificationSource`
(capped at 366 days, handling `Audit.SearchRangeTooLarge`) and surfaces completed downloads both inline and in the
topbar notification center via `ExportJobCompleted`.
The Person, Action and Record type comboboxes match display labels locally. Search submits the selected IDs and codes.

## GST Returns registration capability

The active-shop details response supplies `canUseGstReturns`. The Finance navigation and GST report routes require
this capability in addition to the owner/manager permission. Loading, failed and older responses without the field
keep the entry unavailable. Missing shop selection, offline status and restricted data access resolve the gate
as denied. Reconnect and committed profile updates trigger a new scoped read. Only owners and managers of a
Regular shop read its filing profile. The API must be deployed before this web gate.

### Online checkout GST mode

Checkout uses the resolved `salesGstMode` from active-shop details to hide GST controls only in
online `NoGst` mode. A pending, failed or stale shop read cannot enable that mode. The cart keeps
stored line inputs for checkout. A4 and thermal views use the receipt type and
seller regime in the document snapshot so reprints keep the original treatment after a profile change.

### Offline checkout GST mode

Offline preview checks the signed permit against the active owner, lease and usable snapshot. Restoring or changing
the selected till reruns preview. Offline services require an unregistered lease. Finalization makes
the decision again under the device issuance lock and uses the selected quantities, discounts and captured
catalogue prices. The unregistered rule sets the line tax rate and tax-included flag to zero and false before
money calculations, and omits HSN/SAC. Finalization validates the document before claiming the number. A retry
with the same checkout ID reads the durable queued receipt. Printing and sync read its frozen document and prices.

### Catalogue and receiving GST mode

Catalogue and receiving forms use the active shop's resolved `salesGstMode`. Barcode details still
populate product identity, prices and purchase defaults. Barcode scans wait for the active shop's profile before
applying GST defaults or auto-adding the row. A shop switch invalidates the lookup, and a same-shop refresh
lets the lookup use the resolved profile. Edits with hidden tax fields omit those fields from item and service PATCH requests. New bulk and
PO submissions freeze zero sales GST in `NoGst` mode while retaining the purchase inputs. Already
submitted drafts replay with the same operation key and payload.

### GST activation, offline cutover, and catalogue preparation

- **Stale checkout fencing**: Online sale submission (`NewSalePageCartSubmitService`) sends `expectedTaxProfileRevision` from the active checkout preview and blocks unreviewed lines (`requiresSalesGstReview`) before creating a checkout intent. On `Sale.TaxProfileChanged`, `NewSalePageLifecycleService` refreshes shop GST context and sale preview, discards stale tender assumptions, retains the cart, and requires explicit cashier confirmation.
- **Offline snapshot eligibility**: Offline snapshots persist `taxProfileRevision`, `gstConversionRevision`, and per-sellable `requiresSalesGstReview`. `prepareInventory` refuses unreviewed sellables (`GST_REVIEW_REQUIRED`) and snapshots on converted shops that lack review eligibility (`GST_SNAPSHOT_REFRESH_REQUIRED`).
- **Owner activation & preparation workspace**: Shop Settings (`tax` tab) captures optional `gstRegistrationDate` separately from `taxProfileActivatedAt` and hosts `ShopOfflineCutoverPanelComponent` for starting/cancelling offline cutover drains and jumping to `/shops/gst-preparation`. The lazy owner workspace `/shops/gst-preparation` (`GstCataloguePreparationPageComponent`) supports starting/resuming durable scans, retrying failed lookups, single-sellable GST approval (`KeepSellingPrice` default vs `AddGstToSellingPrice` customer total preview), and cross-page bulk apply preview + idempotent confirmation.
