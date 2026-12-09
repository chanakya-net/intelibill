# Merchant Web Patterns

How code in the merchant web app is written. Repository-wide rules, the Angular ones included, are in
[`.agents/rules/maintainability.md`](../../../../.agents/rules/maintainability.md); design and invariants are in
[architecture.md](architecture.md). Before adding code, copy the nearest existing feature.

## Adding a feature

- Code lives in `src/app/features/<feature>/`: `pages/`, `components/`, `services/`, `state/`.
- Pages are lazy routes under the shell in `core/layout/shell.routes.ts`. A guard goes on the highest route it
  covers.
- Store state that several pages share is registered with `provideState` on the shell route. The root store holds
  app-wide UI state only.

Print preview pages use `closePrintView` with their list route as the fallback when the browser cannot go back or close the tab.
The purchase return debit note uses the A4 preview layout. Its line table scrolls within the sheet on narrow screens
and prints at the full page width.

## Calling the API

- Requests are made in a feature service or store effect, on `API_BASE_URL`, with types from `@intelibill/api`.
- A request for the current user and shop is sent with `scopedRequestContext(owner)`, where `owner` is captured
  when the work starts, not when the answer arrives.
- A write that must finish before the tab may switch shop holds `ShopContextService.beginMutation()` until it has
  an outcome.
- Refusals are read with `shared/utils/problem-code.util.ts` and mapped to translation keys in one map per area.
- A cross-cutting HTTP concern is an interceptor in `core/interceptors/`, registered in `app.config.ts`.

## Surviving a change of owner

- State in the store is reset for you. State kept anywhere else (a service field, a timer, a subscription) is
  cleared in a `ShopContextService.onDetach` hook.
- Records stored in IndexedDB carry the user and shop in their key, and are read back only for that owner.

## Writes that must not be lost

Build on `FinancialActionDraftStore` (`core/services/`), as the till, sale cancellation and receipt cost correction
drafts do:

1. Store the operation key and the exact request, then send it.
2. On a lost answer, offer Check (a read-only lookup) and Retry (the stored request, unchanged). Never create a
   new key for the same intent.
3. After confirmation, keep a confirmed record until clean-up, so another tab cannot send it again.

## Lists

A server-paged list keeps its whole query (search, filter, page, size) in the store. Each load has a request id and
the reducer drops answers for another id. A change to search or filter returns to page 1. The customer, supplier
and expense lists are the reference.

## Realtime

Subscribe through `HubConnectionFactory`. A notice triggers a refetch through the view's normal scoped request;
the view keeps showing what it has until the new answer arrives.

## UI

- Use `@intelibill/ui` components first. For drawers, popovers, collapsibles and tabs, import the Spartan directive
  from `@spartan-ng/brain/<entry>`.
- Styles shared by several components belong in the kit as `ib-` classes; a component keeps only its own rules.
  Portaled overlays are styled in the global `ib-kit` layer with `--ib-*` tokens.
- Loading pages and panels use `PageSkeletonComponent`.
- The dashboard date and chart selectors use `ib-seg-filter` with `aria-pressed` for palette-aware selection.
- The New Sale batch picker skips blocked rows during arrow navigation and sends Enter through the same quantity
  validation and cart action as Add to Cart.
- New text goes into all nine files in `public/assets/i18n/` in the same change. A feature checks its own keys in
  every locale with an `i18n-coverage.spec.ts`.

### Tables and record lists

- Mark a table-led route with `ib-table-page`. Use `ib-table-fill` on the card that holds the rendered rows and intermediate flex columns
  leading to the records, then `ib-table-viewport ib-table-viewport--fill` on the table or its mobile card list.
  The shell provides the available height and keeps the mobile navigation clear of the paginator.
- Keep filters, pagination and actions outside the record viewport. Keep the table header inside it so the
  header sticks and tracks the columns on horizontal scroll. Give the viewport a translated name and
  keyboard focus. Use an overlay for row menus that must extend past a clipped scroll boundary.
- Use the merchant shell's padding for table-led routes. Table-led routes use the compact Command Strip header
  and single-row segmented KPI ticker provided by `ib-table-page` (and `ib-kpi-ticker` on Dashboard); avoid
  repeating page titles, eyebrows, or KPI chips inside the table panel header. Collapse secondary multi-field
  filters behind a toggle row where needed, keep filters on a single row where space permits, and use the
  pagination footer for totals that belong with the result count.
- For resizable lists, use the shared `IbPagination` with the translated `common.pagination` labels.
  Handle `pageSizeChange` by returning to the first page and keeping the active filters.
  Keep the footer available on single-page and empty results so operators can still change the page size.
- Supplier Returns searches the matching shop records on the server. Its KPI values describe the displayed
  page, and its footer count describes all matching returns.
- The shop subscription cue renders as a compact inline status pill in the shell topbar so it does not consume
  vertical viewport height above page content.
- In details, editors and forms with multiple record collections, use a bounded `ib-table-viewport` per
  collection. Table-led dialogs can place their actions in the shared dialog footer. Let shorter windows
  scroll the surrounding content as needed to reach every control.
- Tills & day close uses the server's session count to show a single panel when no sessions exist. An empty status
  filter keeps the session history controls available. The fixed-size history pager appears when another page is reachable.
- Discount Rules shows a compact empty state below the filters when there are no matches. It keeps a selected rule's
  details after disabling it and shows its fixed-size pager when another page is reachable.
- The till inspector pages transactions and source records independently of session history. Its pager follows the
  active collection's total and sizes pages to the available height using rendered rows. Inventory editors group fields above
  full-width policy or stock summaries so an expanded section can use the entire dialog width.
- Use `IbDataTable` with `scrollLabel` where it fits the rows. Use the same viewport on specialized markup
  for grouped sections, bulk selection or editable cells. Print documents keep their own pagination.

## Tests

- Specs sit beside the code; each builds what it tests through one `setup()` helper.
- A flow across pages and storage gets a mocked Playwright spec in `tests/ui-audit/mock/`. Anything that needs the
  built service worker or real IndexedDB recovery goes in `tests/ui-audit/release/`.
