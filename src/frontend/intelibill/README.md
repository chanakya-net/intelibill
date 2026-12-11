# Merchant Web

The merchant web app: point of sale, stock, purchasing, customer and supplier accounts, tills, subscription and
offline selling for shop owners and staff. It is a client-rendered Angular PWA (project name `INVENTORY`) that talks
only to the [merchant API](../../backend/intelibill/README.md). Shared UI and API types come from
[`@intelibill/ui` and `@intelibill/api`](../shared/README.md).

When creating their first shop or adding a new shop, an owner can look up a GSTIN to prefill its registration and
address, or enter the details manually with or without GST. The owner reviews the prefilled fields and confirms
e-invoicing applicability before creating the shop. A lookup indicator shows what the provider reported. If the GST
registration is pending, the form counts down until the owner can retry the lookup.

The Suppliers directory searches GSTIN prefixes. Supplier add and edit collect GST registration details,
and customer add and edit offer a registration type when the identifier is entered. Add Supplier and Add
Customer start with GST lookup or manual entry, then show editable details with a compact action to look up
the GSTIN again. A pending lookup displays a countdown before another attempt is available. A shop owner
can create both records together by selecting the other role and supplying the required contact or address
details.

Open Supplier bills from Purchasing or from a supplier's details. Choose receipt lots from the
supplier, purchase order, or receiving confirmation, or enter a standalone bill. Enter the supplier's
purchase GST amounts and printed bill total to see the calculated totals before recording. The owner can
void a recorded bill from its detail page. Reverse-charge bills accept an external self-invoice reference.

For a return of billed lots, open the commercial debit note from the return detail. Enter one supplier
credit note per original invoice when you accept the credit. For operating or capital expenses, enable
GST bill details when recording or correcting the expense and reconcile the calculated supplier total.
Owners manage the payable and inventory cost switches in Shop settings. To exercise the flows in Docker, follow
the [supplier GST testing guide](tests/supplier-gst-manual.md).

Owners and managers can open GST Returns → GSTR-2B reconciliation to import a GST portal JSON statement for
a return month, review import history, rematch supplier bills, resolve cases, and download reconciliation and
IMS advice workbooks. Apply IMS decisions manually on the GST portal.
The reconciliation totals compare documents from the upload with supplier bills.
Follow the [local GSTR-2B testing guide](tests/gstr2b-manual.md) to exercise import, cases and downloads.

Design, state, storage and offline rules: [architecture_doc/architecture.md](architecture_doc/architecture.md).
How code is written: [architecture_doc/patterns.md](architecture_doc/patterns.md).

Long tables fill the available page space and scroll inside the page or dialog. Sales History keeps the
results and cancellation totals in the pagination footer. Tills & day close shows one empty panel for a shop with no
sessions. When sessions exist, select one to page through its transactions or source records. The right pane fits as
many rows as its height allows before paging.
Open **Session details** for cash totals, counts and review actions. Use the
[table layout pattern](architecture_doc/patterns.md#tables-and-record-lists) for new records screens.
Discount Rules keeps search, filters and **Create rule** available when there are no matching rules.
The purchase return debit note opens in an A4 preview with the issuer, supplier, original invoices and tax amounts.
The dashboard date range and chart selectors both highlight the active choice with the current palette accent.
In the New Sale batch picker, use Up or Down to choose a batch, Tab to edit quantity, and Enter to add it to the cart.

When changing an active paid plan or its billing period, checkout shows the full new price, the credit for unused
paid time and the balance due. A full month or year starts when the switch takes effect. If the credit covers
the new price, the current term continues and the merchant can renew later. The quote discloses the billing review for late payments.

On invoice, credit-note and purchase-order print previews, **Close** returns to the previous merchant screen
or closes the separate print tab.

Bun `1.3.11` only, never `npm` or `yarn`. The single lockfile is the root `bun.lock`.

## Navigation

The sidebar groups pages under Sales, Inventory, Purchasing, Finance, and Shop settings. Select the panel icon
beside the Intelibill logo to collapse the desktop sidebar. Select an icon in the collapsed rail to open that
group. On a phone, open the same groups from **More**. The active page stripe follows the current color palette.

## Commands

Run from `src/frontend/intelibill`.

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

# Scoped palette UI audits (desktop 1440x900 + phone 360x800; keep audit:ui:release opt-in)
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-matrix'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/inventory-adjustments.spec.ts tests/ui-audit/mock/inventory-batches-list.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-state'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/public-pages.spec.ts tests/ui-audit/mock/shell-layout.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-public|@palette-live'
bun x playwright test --config playwright.config.ts tests/ui-audit/mock/style-coverage.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@palette-route'
UI_AUDIT_REQUIRE_BASELINE=1 bun x playwright test --config playwright.config.ts tests/ui-audit/login-page.spec.ts tests/ui-audit/mock/inventory-list.spec.ts tests/ui-audit/mock/new-sale-pos.spec.ts --project=chromium-desktop --project=chromium-mobile --grep '@ib-default-baseline'
# Same-origin cross-tab palette storage sync (worker fixture builds both apps)
bun x playwright test --config playwright.config.ts --project=chromium-desktop tests/ui-audit/mock/palette-storage-sync.spec.ts
```

Never ship Angular's bare `ngsw-worker.js`: `bun run build` wraps it with `service-worker/protected-api-worker.js`
so `/api` and `/hubs` always bypass the cache.

Do not run `bun run audit:ui:release` as part of routine changes; run it only when explicitly requested.

## UI audits

Playwright suites under `tests/ui-audit/`. Install the browser once with `bun run audit:ui:setup`.

| Command | Runs |
|---|---|
| `bun run audit:ui:mocked` | Mocked-API screens and print layouts against the dev server. |
| `bun run audit:ui:baseline` | Rewrites the mocked screenshot baselines. Only on purpose. |
| `bun run audit:ui:release` | The production build with service workers on. Build first. Only when explicitly requested. |
| `bun run audit:ui:live` | A smoke run against a real API. Copy `tests/ui-audit/live/live.env.example` first. |
| `bun run audit:ui:onboarding` | Guided onboarding and disconnected receipt parity against a fixture merchant API on its own PostgreSQL. Builds a web bundle with a throwaway permit key. Needs Docker and the .NET SDK. |

Owners and managers can open GST Returns → GSTR-3B worksheet to review the books alongside the available GST return
comparisons and download Excel or PDF. Select a financial year and an applicable monthly or quarterly period.
The worksheet is a draft for accountant review. Owners can prepare the return and record the ARN after external
filing. Filed figures are available as a frozen snapshot alongside the current worksheet.
Follow the [local GSTR-3B testing guide](tests/gstr3b-manual.md) to check figures, snapshots and downloads.

Owners and managers can use **Tally export** for accounting masters, vouchers,
tracked export history, and opening balances. Owners manage company settings,
voucher names and ledger mappings in the Settings tab. Item invoices include stock
and batch details. Follow the [local Tally testing guide](tests/tally-export-manual.md)
to check the browser flow and import the files into TallyPrime.

Shop owners can open **Audit log** (`/audit`) from the Shop settings navigation group to filter recent
shop activity within the 7-day search window, inspect field diffs (with personal fields marked as
redacted changes), and start background `AuditSearch` exports for archived ranges up to 366 days.
Type in the Person, Action or Record type filter to find a choice, then select it and use **Search**.

## GST Returns registration capability

The active-shop details response supplies `canUseGstReturns`. The Finance navigation and GST report routes require
this capability in addition to the owner/manager permission. Loading, failed and older responses without the field
keep the entry unavailable. Active-shop details are read again when the browser returns online.
A failed capability read can also be retried. The API must be deployed before this web gate.

### Online receipts for unregistered sellers

When the active shop is saved as **Unregistered**, online checkout displays final selling prices
and hides GST and HSN/SAC controls. A4 and thermal copies print the declaration on the issued
receipt. The onboarding audit covers a real checkout with a legacy GST rate and checks the receipt
and stock movement against the API and database.

### Offline receipts for unregistered sellers

The signed permit, lease and catalogue snapshot for the current shop supply the offline checkout's pricing context.
An unregistered device receipt uses the same final-price rule and print layouts as online sales. Reconnect to
refresh expired or incomplete issuance authority. The cart and queued receipts remain available.

### Catalogue and receiving for unregistered shops

An **Unregistered** shop enters final selling prices for services and lots. Product and service editors,
stock intake and lot and PO receiving editors hide sales GST and HSN/SAC controls. Barcode details and
supplier cost, document reference and purchase tax choices remain available. Saved sales GST metadata
is preserved when editing existing records. Regular shops retain their catalogue GST fields.
