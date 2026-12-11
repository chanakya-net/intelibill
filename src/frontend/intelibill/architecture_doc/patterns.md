# Merchant Web Patterns

Merchant-specific coding and layout patterns. Repository-wide Angular rules live in
[`.agents/rules/maintainability.md`](../../../../.agents/rules/maintainability.md); system invariants live in
[architecture.md](architecture.md).

## Feature routes and state

- Register lazy feature pages under the shell in `core/layout/shell.routes.ts`, placing guards on the highest route
  they protect.
- Register NgRx state shared across pages with `provideState` on the shell route; keep the root store strictly for
  app-wide UI state.
- Standalone print preview pages exit through `closePrintView` with their feature list route as the fallback when the
  browser cannot go back or close the tab.

## Calling the API

- Capture `owner` when work starts and attach `scopedRequestContext(owner)` to requests against `API_BASE_URL` using
  `@intelibill/api` contracts.
- Hold `ShopContextService.beginMutation()` across any write that must settle before the tab is allowed to switch shop.
- Extract error codes with `shared/utils/problem-code.util.ts` and map them to translation keys in one map per feature.
- Implement cross-cutting HTTP concerns as functional interceptors in `core/interceptors/` registered in `app.config.ts`.

## Surviving a change of owner

- NgRx slices reset automatically on shop or user detach; clear any state held outside the store (service fields,
  timers, subscriptions) in a `ShopContextService.onDetach` hook.
- Include both user ID and shop ID in every IndexedDB key and read records back only for that owner.

## Writes that must not be lost

Build money, stock, and commercial mutations on `FinancialActionDraftStore` (`core/services/`):

1. Persist the operation key and exact request payload before sending.
2. On a lost response, offer **Check** (read-only status lookup) and **Retry** (replaying the stored request with the
   same operation key — never mint a new key for the same intent).
3. Retain a confirmed marker until clean-up so sibling tabs cannot resubmit it.

## Lists and realtime updates

- Keep the full query (search, filters, page, page size) in the store, tag each load with a `requestId` so the reducer
  drops out-of-order responses, and reset to page 1 whenever search or filters change.
- Connect to SignalR hubs through `HubConnectionFactory`; hub events trigger a normal scoped refetch while the view
  keeps rendering existing data until the new response arrives.

## UI and i18n

- Use `PageSkeletonComponent` for page and panel loading states.
- Validate feature translation keys across every shipped locale in `public/assets/i18n/` with a per-feature
  `i18n-coverage.spec.ts`.

### Tables and record lists

- Mark table-led routes with `ib-table-page`, place `ib-table-fill` on the flex card and intermediate columns leading
  to the records, and apply `ib-table-viewport ib-table-viewport--fill` to the table or mobile card list (or pass a
  translated `scrollLabel` to `IbDataTable`).
- Keep filters, actions, and `IbPagination` (resetting to page 1 on `pageSizeChange`) outside the scroll viewport, and
  keep sticky column headers inside it with keyboard focus and overlays for row menus that cross clipped boundaries.
- In detail views, editors, and dialogs with multiple record collections, give each collection its own bounded
  `ib-table-viewport`; print documents manage their own pagination.

## Tests

- Cross-page and storage flows against stubbed HTTP belong in `tests/ui-audit/mock/`.
- Flows requiring the production wrapped service worker, offline asset pack, or real IndexedDB crash/reload recovery
  belong in `tests/ui-audit/release/`.
