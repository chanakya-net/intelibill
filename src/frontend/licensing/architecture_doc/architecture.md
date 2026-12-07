# Admin Web Architecture

Scope: the licensing Admin Angular app in `src/frontend/licensing` (Angular project `ADMIN`, the
"Provider Console"). Other projects are referenced by link only:

- Shared web packages: [`../../shared/architecture_doc/architecture.md`](../../shared/architecture_doc/architecture.md)
- Licensing backend (the API this app calls): [`../../../backend/licensing/architecture_doc/architecture.md`](../../../backend/licensing/architecture_doc/architecture.md)
- Merchant web app: [`../../intelibill/architecture_doc/architecture.md`](../../intelibill/architecture_doc/architecture.md)

Setup, scripts and serving are in the [README](../README.md).

## Folder structure

```text
src/
├── index.html                 # <adm-root>, lang="en", <base href="/">
├── main.ts                    # bootstrapApplication(App, appConfig)
├── styles.css                 # global styles and admin design tokens
└── app/
    ├── app.ts / app.html / app.css  # root shell (console shell or auth shell)
    ├── console-navigation.ts  # grant-filtered search and shortcut destinations
    ├── console-workspaces.ts  # workspace entry selection for shell navigation and overview
    ├── app.config.ts          # providers and the whole route table
    ├── landing-page.component.*
    ├── core/
    │   ├── auth/
    │   │   ├── admin-refresh-coordinator.ts          # cross-tab session coordination
    │   │   ├── admin-session.interceptor.ts          # the only HTTP interceptor
    │   │   └── admin-browser-coordination.testing.ts # test stubs for localStorage / Web Locks
    │   ├── i18n/              # Transloco loader and active language signal (9 locales)
    │   ├── live/              # SignalR live-update clients
    │   └── ui/                # shared workspace primitives (header, tabs, profile popover, shortcuts, CSS)
    └── features/
        ├── form-page.css      # shared stylesheet for the auth form pages
        ├── auth/              # session service, guard, sign-in, bootstrap, mfa-enrollment/, recovery/
        ├── security/sessions/ # device sessions
        ├── admin-users/       # capabilities, invitations
        ├── audit/             # identity audit log
        ├── accounts/          # status, courtesy grants, trial extensions, device permits
        ├── notifications/     # scheduled notification and email delivery preview
        ├── overview/          # account access overview and decision timeline
        ├── attention/         # finance and access/delivery attention queues
        ├── reports/           # billing money report
        ├── restrictions/      # suspensions, reopening review
        ├── coverage-exceptions/
        ├── payments/          # manual payments, review/, refunds/ (intake)
        ├── refunds/           # refund approval
        ├── documents/         # billing documents
        └── catalogue/         # plans, trial policy, publication, retirement
```

Conventions visible in the code:

- Every component is standalone, `ChangeDetectionStrategy.OnPush`, selector prefix `adm-`.
- A feature folder holds page components (`*.component.ts/.html/.css`), one or more
  `*-api.service.ts` wrappers over `HttpClient`, optional `*-drafts.ts` persistence helpers, and
  `*.spec.ts` tests beside the code. Services are `providedIn: 'root'`.
- There are no feature route files; all routes are declared inline in `app.config.ts`.

## Bootstrap and providers

`app.config.ts` registers:

- `{ provide: IB_THEME_APP_ID, useValue: 'licensing' }` from `@intelibill/ui/theme`, scoping palette
  persistence and cross-tab sync to the licensing app identity
- `provideBrowserGlobalErrorListeners()`, `provideAnimationsAsync()`
- `provideHttpClient(withInterceptors([adminSessionInterceptor]))`
- `provideTransloco(...)` with `AdminTranslocoLoader` and the 9 supported locale codes
- `{ provide: SESSION_PORT, useExisting: AdminSessionService }`, binding the shared session port
  from `@intelibill/api` to this app's session service
- `provideRouter([...], withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' }))`

PrimeNG, `@primeuix/themes`, and PrimeIcons have been removed (PrimeNG 22+ commercial PrimeUI License is incompatible with `AGPL-3.0-only`); the UI stack uses **Spartan/UI (`@spartan-ng/brain` 1.11) + Bazaar Ledger Helm (`@intelibill/ui`) + `@angular/cdk` 22.3 + Tailwind CSS 4.3**.

## Routing

All routes are lazy `loadComponent` entries. `**` redirects to `''`.

| Path | Component | Guarded by `requireAdminSession` |
|---|---|---|
| `` | `LandingPageComponent` | yes |
| `security/sessions` | `SessionsPageComponent` | yes |
| `security/recovery` | `ReviewRecoveryPageComponent` | yes |
| `audit` | `AuditPageComponent` | yes |
| `accounts` | `AccountStatusPageComponent` | yes |
| `accounts/:accountId/timeline` | `AccountTimelinePageComponent` | yes |
| `accounts/:accountId/coverage-exceptions`, `coverage-exceptions` | `CoverageExceptionPageComponent` | yes |
| `accounts/:accountId/coverage-transfers` | `TransferReviewPageComponent` | yes |
| `attention/access` | `AccessAttentionPageComponent` | yes |
| `attention/finance` | `FinanceAttentionPageComponent` | yes |
| `reports/money` | `BillingMoneyReportPageComponent` | yes |
| `restrictions` | `SuspensionPageComponent` | yes |
| `restrictions/reopening` | `ReopeningReviewComponent` | yes |
| `payments` | `ManualPaymentPageComponent` | yes |
| `payments/review` | `PaymentReviewPageComponent` | yes |
| `payments/refunds` | `RefundIntakePageComponent` | yes |
| `payments/refunds/:account/:request/approve` | `RefundApprovalPageComponent` | yes |
| `payments/documents` | `BillingDocumentPageComponent` | yes |
| `catalogue` | `CataloguePageComponent` | yes |
| `admin-users` | `AdminCapabilitiesPageComponent` | yes |
| `admin-users/invite` | `InviteAdminPageComponent` | yes |
| `auth/sign-in` | `SignInPageComponent` | no |
| `auth/recovery` | `RecoverAccessPageComponent` | no |
| `auth/bootstrap`, `auth/bootstrap/enrollment` (`data.enrollment`) | `BootstrapPageComponent` | no |
| `auth/invitation` | `AcceptInvitationPageComponent` | no |
| `auth/mfa-enrollment` | `MfaEnrollmentPageComponent` | no |

The root component (`app.ts`) renders one of two shells and mounts the shared hosts (`<ib-form-section-styles />`, `<ib-command-palette>`, `<ib-shortcuts-dialog>`, `<ib-confirm-host>`, `<ib-toast-host>`):

- **Console shell** (collapsible Bazaar Ledger desktop sidebar `var(--ib-sidebar-w)` → `var(--ib-sidebar-collapsed-w)` persisted under `intelibill.licensing.sidebar-collapsed.v1` with the Provider Console receipt-and-gear icon from `public/favicon.svg`, capability-filtered workspaces, palette-aware active stripe `var(--ib-nav-active-indicator)`, and a bottom Spartan `BrnPopover` Profile Popover holding appearance/5-palette toggle, language selector, My Sessions link, and sign-out; topbar with `⌘K` command-palette trigger, Spartan `BrnPopover` language switcher, compact `<ib-theme-toggle>` appearance popover, shortcuts `?` button, and sign-out) when the session state is `authenticated` and the URL does not start with `/auth/`.
- **Auth shell** (brand bar with the Provider Console icon, compact `<ib-theme-toggle>` appearance popover, and a centred stage) otherwise.

The route inventory in `console-navigation.ts` is filtered by the current session's capabilities.
`console-workspaces.ts` uses that inventory to select each workspace's first permitted route.
Work queue, Billing, Catalogue and Administration have one navigation entry each. Accounts discloses
its distinct destinations. The parent remains active across child routes, including refund approval,
the money report and account-specific drill-downs. My sessions is the personal fallback for users
without governance grants. The Overview uses the same workspace definitions. Search and keyboard
shortcuts retain individual permitted destinations. Route guards and feature-level authorization
continue to enforce access independently of the shell.

At 640 px and below, workspaces with four or more sections render a native selector. Route-backed
sections preserve their query parameters and local sections retain their component state.

Below 960 px the desktop sidebar is unmounted and navigation opens in a portaled left-side Spartan `BrnSheet` (`BrnSheetOverlay`, `BrnSheetContent`, `BrnSheetTitle`, `BrnSheetClose`, `side="left"`) with CDK focus trapping, Escape/backdrop dismissal, inline appearance controls, and focus restoration to the toggle button; selecting a route closes the sheet and moves focus to the destination heading. Shared hosts and controls (`IbButtonDirective`, `IbDialogComponent`, `IbShortcutsDialogComponent`, `IbConfirmHostComponent`, `IbCommandPaletteComponent`, `IbSegmentedControlComponent`) are Bazaar Ledger Helm components over Spartan `BrnButton`, `BrnDialog`, `BrnAlertDialog`, `BrnCommand`, and `BrnToggleGroup`.

When authenticated inside the console shell, `App` registers global shortcuts and command-palette entries with `IbShortcutRegistryService`: `⌘K`/`Ctrl+K` (command palette), `?` (shortcuts dialog), `Alt+Shift+M` (cycle theme mode while preserving the active palette), plus capability-filtered navigation shortcuts — `Alt+Shift+H` (Overview), `Alt+Shift+A` (Accounts / Device Permits), `Alt+Shift+F` (Finance Attention), `Alt+Shift+X` (Access Attention), `Alt+Shift+P` (Payments), `Alt+Shift+R` (Money Report), `Alt+Shift+C` (Catalogue), and `Alt+Shift+L` (Audit Log) — alongside per-screen shortcuts (`/`, `R`, etc.).

## Authentication and session flow

### Session model

The app holds no token. `AdminRefreshCoordinator` documents that the session lives in HttpOnly
cookies; the browser only reads `GET /api/admin/auth/session`, which returns
`{ capabilities, adminId, sessionId, accessExpiresAt }`.

`AdminSessionService` (`features/auth/admin-session.service.ts`) exposes read-only signals: `state`
(`authenticated` / `unauthenticated`), `capabilities`, `notice` (`none`, `expired`, `ended`,
`uncertain`), `signOutNotice`, `sessionId`, `adminId`.

- `check(explicit)` reads the session endpoint and resolves to `active`, `ended` or `uncertain`.
  Network failures, `408`, `429` and `5xx` count as `uncertain`, not as a sign-out.
- On a successful read it sets a timer for `accessExpiresAt`; when it fires, grants are cleared and
  `notice` becomes `expired`. There is no background renewal (the code comment states that renewing
  without user activity would defeat the idle limit). Pages offer a user-triggered `check(true)`.
- `settle(...)` clears capabilities, ids and state whenever a session is ended or unconfirmed.

### Guard

`requireAdminSession` calls `check()` and redirects to `/auth/sign-in` only when the result is
`ended`. An `uncertain` result lets navigation proceed so the page can offer a retry.

### Sign-in and MFA

`SignInPageComponent` fetches a request token from `GET /api/admin/auth/sign-in/context`, then
submits email, password and the authenticator code in one `POST /api/admin/auth/sign-in` with the
token in `X-Admin-CSRF` (through `AdminRefreshCoordinator.signIn`). Password and code inputs are
cleared before the request is sent. After sign-in the page navigates to `/`, to a safe relative
`returnTo` target (starting with `/`, excluding `//`, `/\`, protocols, and `/auth/*`, preserving an
optional `exception` query parameter for MFA re-authentication flows), or to a payment, review,
refund or invoice page when the matching query parameters are present (`paymentAccount` +
`paymentOrder`, `reviewAccount`, `refundAccount` + `refundRequest`, `invoiceAccount` +
`invoiceOrder`).

Enrollment paths, all under `/api/admin/auth/...` and using an `X-Bootstrap-CSRF` request token:

- **First owner bootstrap** (`auth/bootstrap`): reads `bootstrap/context`, submits a setup proof and
  password, then moves to `auth/bootstrap/enrollment`, which can also resume a pending enrollment
  with email and password.
- **Invitation** (`auth/invitation`): the invitation token is read from the URL fragment and the
  address bar is immediately replaced with `/auth/invitation`; the token is sent only in a POST body.
- **Authenticator enrollment** (`auth/mfa-enrollment`): `bootstrap/enrollment/mfa` supplies the
  token, `/start` returns the setup secret and `otpauthUri` (rendered strictly client-side as an SVG QR code
  alongside the manual setup key and copy button), and `/verify` returns one-time recovery codes. Secret, URI,
  codes and token are held in component signals/fields and cleared on verify, error and `pagehide`.
- **Recovery** (`auth/recovery`): redeems a recovery code, a reset token or a continuation key
  together with the account password at `recovery/{code|reset|continue}` (`X-Admin-CSRF`), then
  navigates to `auth/mfa-enrollment`. `security/recovery` is the signed-in reviewer page that issues
  a reset through `POST /api/admin/recovery/resets`.

### Interceptor and cross-tab coordination

`adminSessionInterceptor` acts only on URLs matching
`/api/admin/(auth/session|invitations|access|audit|sessions|recovery|users)`; all other requests
pass through untouched. For matching requests it:

1. Refuses immediately with `AdminSessionChangedError` (a synthetic `401`) if a sign-out is recorded.
2. On a `401`, asks the coordinator to renew, then retries the request once under a shared lock.
3. Ends the session locally when renewal is rejected or the retry is `401`; reports status `0`
   ("Session renewal outcome unknown") and marks the session `uncertain` when the outcome is unknown.
4. Discards a successful response if the session generation changed while it was in flight.

`AdminRefreshCoordinator` serialises every change to the cookie pair across tabs:

- Uses the Web Locks API (`navigator.locks`, lock `intelibill-admin-session-renewal`); if the API is
  missing, coordination fails and outcomes are treated as unknown.
- Stores `{ generation, state }` in `localStorage` under
  `intelibill.admin.session-coordination.v1`, with states `ready`, `pending`, `replacing`,
  `uncertain`, `ended`, `signed-out`, plus a per-generation sign-out intent key. This is coordination
  metadata only, never a credential.
- Uses its own `HttpClient` built on `HttpBackend`, so its calls bypass the interceptor.
- Refresh: `GET sign-in/context` then `POST /api/admin/auth/refresh` with `X-Admin-CSRF`.
- Sign-out: `GET sign-in/context` then `POST /api/admin/auth/sign-out`. An unconfirmed sign-out
  stays visible as `unconfirmed` and can be retried.
- Other tabs learn of changes through `storage` events; `App` navigates to `/auth/sign-in` when a
  sign-out notice appears outside `/auth/`.

## State management

There is no global store. State is held in:

- **Signals in services and components** (`signal`, `computed`, `effect`, `toSignal`). The session
  service is the only app-wide state.
- **Route and query parameters** for the account, order, request or operation being worked on.
  Catalogue publication and retirement keep their operation key in the `publication` / `retirement`
  query parameter via `Location.replaceState`.
- **Durable drafts for pending writes.** A command with an `operationKey` is persisted before the
  request is sent, so a reload, second tab or lost response resumes the original operation:
  - IndexedDB with `durability: 'strict'`: `PaymentDraftStore` (`payments/manual-payment-drafts.ts`,
    revision compare-and-set) and its subclasses for manual payments, payment reviews, refund
    approvals, coverage exceptions and billing documents; separate stores for suspensions,
    reopenings and trial extensions. Database names start with `intelibill.admin.`.
  - `localStorage` for complimentary grants (`intelibill.admin.complimentary-grant.v1.*`).
  - `sessionStorage` for a pending plan retirement (`catalogue.retirement.*`).
  IndexedDB and `localStorage` drafts are keyed by administrator id plus account (and order where
  relevant); the retirement record is accepted only for the administrator id that wrote it.

## Feature areas

| Folder | Pages / purpose | API prefix (under `/api/admin`) |
|---|---|---|
| `auth` | Sign-in, bootstrap, MFA enrollment, recovery, session service and guard | `auth/*`, `recovery/resets` |
| `security/sessions` | List device sessions, revoke one with a reason | `sessions` |
| `admin-users` | Administrator capabilities, invite, accept invitation | `users`, `invitations`, `auth/invitation` |
| `audit` | Provider-identity audit history with filters and cursor paging | `audit` |
| `accounts` | Account status, closures, cancellation detail, complimentary grants, trial extensions, device permits | `accounts/{id}/status`, `closures`, `subscriptions/{term}/cancellation`, `grants/complimentary`, `shops/{shop}/trial-extensions`, `device-permits` |
| `notifications` | Read-only scheduled notice and email delivery preview (mounted in account status; Support redacted) | `accounts/{id}/notifications` |
| `overview` | Account access overview and decision timeline | `accounts/{id}/access-overview`, `accounts/{id}/timeline` |
| `restrictions` | Suspension preview/apply/release, reopening review | `accounts/{id}/restrictions`, `accounts/{id}/closures/{closure}/shops/{shop}/reopening` |
| `coverage-exceptions` | Coverage replacement exceptions, transfer review | `accounts/{id}/coverage-replacement-exceptions` |
| `payments` | Manual payments, confirmations, payment routing, funds review, refund intake | `accounts/{id}/orders/{order}/manual-payments`, `payment-confirmations`, `payment-routing`, `accounts/{id}/payment-reviews`, `refund-requests` |
| `refunds` | Refund approval | `accounts/{id}/refund-requests/{request}` |
| `attention` | Finance and access/delivery attention queues linking existing workflows | `attention/finance`, `attention/access` |
| `reports` | Billing money report (verified receipts, confirmed/pending refunds, unpaid orders including net plan-switch charges, forecast; settlement unavailable) | `reports/money` |
| `documents` | Billing document upload and supersede (SHA-256 digest via `crypto.subtle`) | `accounts/{id}/orders/{order}/billing-documents` |
| `catalogue` | Plan drafts, trial policy, publication, retirement, history | `plans`, `trial-policy/draft`, `catalogue/*` |

## API access and proxying

- All calls use same-origin relative URLs under `/api/admin`. There is no environment file or API
  base URL setting in this app.
- Writes fetch a request token first (`GET /api/admin/auth/sign-in/context`, or the bootstrap or
  invitation context for enrollment flows) and send it as `X-Admin-CSRF` or `X-Bootstrap-CSRF`.
- Account-scoped operational services also send the current session id as `X-Admin-Session`.
- Direct links from the access attention queue revalidate the exact item within the selected account.
  A `503` retries once while that account link is still current. Authority failures surface immediately.
- List endpoints are cursor paged (`nextCursor`); account status and device permits read every page
  before returning.
- Error handling reads the problem `code` with `problemCode` from `@intelibill/api` and maps it to
  fixed English messages.
- In production `server.mjs` proxies `/api/admin` to `API_ORIGIN` (see below). `angular.json` has no
  dev-server proxy configuration.

## Shared packages

Resolved by `tsconfig.json` path aliases to source under `src/frontend/shared` (details in the
[shared packages doc](../../shared/architecture_doc/architecture.md)):

- `@intelibill/api`: `SESSION_PORT` / `SessionPort` / `SessionState`, `problemCode`,
  `EntitlementSynchronization`, `validRefundOutcome` / `RefundOutcome`.
- `@intelibill/ui`: `FormSectionStylesComponent` (mounted once in the root template),
  `formatZonedInstant` and `ZonedInstantComponent` (`ib-zoned-instant`), `IbThemeService` /
  `IbThemeToggleComponent`, `IbShortcutRegistryService` / `IbCommandPaletteComponent` /
  `IbShortcutsDialogComponent` / `IbKbdComponent`, and shared UI kit primitives (`IbButtonDirective`,
  `IbPageHeaderComponent`, `IbKpiStripComponent`, `IbCardComponent`, `IbTagComponent`,
  `IbEmptyStateComponent`, `IbErrorBannerComponent`, `IbDialogComponent`, `IbConfirmService` /
  `IbConfirmHostComponent`, `IbSegmentedControlComponent`, `IbPaginationComponent`,
  `IbDataTableComponent`, `IbToastService` / `IbToastHostComponent`).
- `@intelibill/ui/styles/{fonts,tokens,base}.css`, imported by `src/styles.css`.
- Font files (`Plus Jakarta Sans` 500–800 and `IBM Plex Sans` 400–700 WOFF2) are copied from `node_modules/@intelibill/ui/fonts` to `/fonts` by the `assets` entry in `angular.json`.

## Styling, theme and i18n

- `src/styles.css` imports the shared `fonts.css`, `@angular/cdk/overlay-prebuilt.css`, `tailwindcss`, `tokens.css` (Direction A — Bazaar Ledger Helm · Palette A5, Light + Dark `[data-theme="dark"]` + light `@media print`), `base.css`, and the workspace stylesheets under `src/app/core/ui/workspace-{primitives,layout,tables}.css` (defining `.adm-cmd-strip`, `.adm-page-desc`, `.adm-tabs`/`.adm-tab`, `.adm-split`/`.adm-split-pane`/`.adm-master-row`, `.adm-kpi-ticker`, and `.adm-table-page`/`.adm-table-card`/`.adm-filter-bar`/`.adm-table`), then aliases `--adm-*` directly to `--ib-*` and defines admin utility classes (`.adm-page`, `.adm-pill`, `.adm-callout`, plus portaled overlay styles for `.adm-sheet-pane` / `.adm-mobile-sheet`, `.adm-profile-popover`, and `.adm-lang-popover` / `.adm-lang-option`) in the `ib-base` and `ib-kit` cascade layers, including element-level form styling under `main`.
- **Theme & palette persistence.** `app.config.ts` registers `{ provide: IB_THEME_APP_ID, useValue: 'licensing' }` from `@intelibill/ui/theme`. `IbThemeService` defaults brightness to `'system'` (`prefers-color-scheme`) under `intelibill.theme.v1` and persists the selected palette (`ib-default | indigo-ink | cobalt | graphite | lagoon`) under the app-scoped key `intelibill.licensing.palette.v1`, separate from Merchant's `intelibill.merchant.palette.v1`. Missing, cleared, unknown, or legacy mode-only profiles resolve to `ib-default` while preserving the stored brightness mode; storage write failures keep an in-memory selection and same-origin `storage` events sync sibling Provider Console tabs. `App` binds translated labels (`console.shell.themeAppearance`, `console.shell.themeLabel`, `console.shell.themePalette`, `themeLight`, `themeDark`, `themeSystem`, `themeCycle`) across all nine locales onto a shared `<ib-theme-toggle>` template used as a compact popover in both topbars, inside the desktop sidebar Profile Popover (`adm-sidebar-profile-popover`), and inline (`mode="segmented"`) in the mobile navigation sheet; the five canonical palette display names come from `@intelibill/ui`.
- **First paint.** `src/index.html` uses the shared `ib-theme-startup.v1.js` asset with the licensing
  identity. It resolves palette and mode before Angular starts and applies the same screen canvas,
  native colour scheme and browser theme colour as `IbThemeService`. When a preference cannot be
  read, the defaults apply independently so sign-in still opens with a readable mode or palette.
- Component styles are plain CSS files; the auth form pages share `features/form-page.css`.
- Copy is localized with Transloco (`core/i18n/admin-transloco.loader.ts`, nine dictionaries in
  `src/assets/i18n/`). `injectAdminLanguage()` (`core/i18n/admin-languages.ts`) drives `<html lang>`,
  the topbar and profile-popover language switchers, and exact UTC/IST instant formatting via
  `formatZonedInstant` without reissuing API reads. `admin-i18n.spec.ts` verifies key and placeholder
  parity across all nine shipped locales.

## Runtime server and security-relevant behaviour

`server.mjs` (`createAdminServer`, `parseApiOrigin`):

- **Proxy allow-list**: only `/api/admin` and descendants are forwarded. Paths containing a
  backslash, encoded `.`/`/`/`\` (`%2e`, `%2f`, `%5c`) or dot segments are refused, and the resolved
  target must stay on the `API_ORIGIN` origin. Any other `/api` or `/hubs` path answers `404`.
- **Forwarding**: hop-by-hop headers are stripped, the browser-facing `Host` is preserved,
  `x-forwarded-proto` is set to `http` and `x-forwarded-for` to the socket address. Upstream timeout
  is 15 s; failures answer `502` with no detail. The upstream request takes its scheme, host and port
  from `API_ORIGIN` alone; the browser request supplies only the checked path and query.
- **Caching**: proxied responses are always `Cache-Control: no-store` (the upstream value is
  dropped). HTML is `no-cache`; other static files are `public, max-age=3600`. Plain error answers
  are `no-store`.
- **Headers** on every response: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`,
  `Referrer-Policy: no-referrer`. The server sets no `Content-Security-Policy` header.
- **Static files**: `GET`/`HEAD` only (`405` otherwise); paths are confined to the web root; a
  missing path with a file extension is `404`, one without falls back to `index.html`.
- **`API_ORIGIN`** must be a bare `http(s)` origin; the server throws at start-up otherwise.
- **`ADMIN_PUBLIC_ORIGIN`** pins the browser-facing HTTPS authority in Azure Dev.
  HTTP and WebSocket proxy requests require that public host, use the private API
  host for ingress routing and preserve the browser `Origin` for API validation.

Browser side:

- No access or refresh token is stored in JavaScript-reachable storage. `localStorage`,
  `sessionStorage` and IndexedDB hold only session coordination metadata and pending-operation
  drafts as described above.
- No service worker is registered; the release suite asserts zero registrations.
- Secrets handled in the page (password, OTP, setup secret, recovery codes, invitation token) are
  cleared from inputs or signals after use and are sent in POST bodies, not URLs.

## Tests

- **Unit** (`bun run test`): Vitest through `@angular/build:unit-test`; `tsconfig.spec.json` includes
  `src/**/*.spec.ts` with `vitest/globals`. Specs sit beside the code;
  `admin-browser-coordination.testing.ts` stubs `localStorage` and `navigator.locks`, and
  `*.test-utils.ts` files hold feature fixtures.
- **Runtime server** (`node --test tests/server.test.mjs`): starts `createAdminServer` against a
  temporary web root and a stub upstream.
- **Release** (`bun run audit:release`): `tests/release/playwright.release.config.ts` runs Chromium
  with one worker, no retries, locale `en-IN`, time zone `Asia/Kolkata`, traces kept on failure.
  `static-server.ts` serves `dist/ADMIN/browser`, answers `404` for `/api` and `/hubs`, and records
  every requested path; specs stub `/api/admin/**` with `page.route`. For same-origin cross-app
  appearance verification in `admin-landing.spec.ts`, `appearance-profile.fixture.ts` builds the
  Merchant bundle (`../intelibill/dist/INVENTORY/browser`) once in a worker fixture and enables
  per-request root routing on `static-server.ts` (`x-intelibill-app` header with `Cache-Control:
  no-store` and `Vary`). Merchant's `palette-storage-sync.spec.ts` uses the same fixture with
  `licensingBundle: 'build'` to build both apps from the Merchant working directory and verify native
  storage events across live tabs. Suites: `admin-landing`,
  `billing-money-report`, `device-permits`, `finance-attention`, `billing-navigation`, `reopening`,
  `shop-closure`, `suspensions`, several across narrow (320/390 px) and desktop (1440 px) viewports.

## Build output

- `ng build` writes to `dist/ADMIN`; the deployable files are in `dist/ADMIN/browser`.
- Production configuration: `outputHashing: all`, scripts and styles optimised, font inlining off.
- Budgets: initial bundle warning at 800 kB and error at 1 MB; any component style warning at 7 kB
  and error at 12 kB.
- The `development` configuration (used by `ng serve`) disables optimisation and enables source maps.

## Shop registration directory

The registered-shop page uses the shared record picker and the CSRF-protected provider lookup. It binds requests and selections to the current reader session. Removing the registration-read capability clears the page’s selection. The selected canonical ID stays separate from the displayed name, city and stable shop reference.

The admin runtime forwards WebSocket upgrades only on the explicit registered-shop and finance SignalR routes under `/api/admin/live/`. The browser uses the provider cookie and session ID. A reconnect triggers the same bounded HTTP read as a new change, preserving the active filter and the selected record ID. Session revocation clears protected selections.

## Billing record selection

The provider picker submits the selected record ID to the existing action or router. Account and order labels come from purpose-scoped POST lookups using the current administrator session and CSRF token. Filtering, paging and resolving a preselected route use the same API. Parent, session or grant changes invalidate outstanding responses. The receiving action still authorizes the submitted account and child record.

Finance and access queues resolve labels for their loaded rows in bounded batches. Historical amounts, dates and states come from the original facts. Technical references remain available to the authorized reader. Reopening binds a shop-owner-issued consent reference to a specific shop and closure through the existing reviewed decision and retry workflow.

The finance views in a tab share one session-bound WebSocket at `/api/admin/live/finance`. A change or reconnect triggers the existing permission-checked reads. Read-only lists follow the current filter's new continuation chain and replace the visible results together. Revocation clears finance results. Notifications do not submit commands or confirm previews.

An open invoice history follows new versions. If another operator replaces the version under review, the editor keeps the entered metadata and file, clears the previous confirmation, and asks for review against the new version. A pending upload retains its original bytes and recovery operation.

## Provider Console palette audit

The release palette matrix covers the overview and contract-shaped, populated money report in all five palettes,
both resolved modes, and 1440px/390px layouts. It checks rendered colours, values, status/amount contrast,
selected report filters, visible focus, native select affordance contrast, and in-place report palette switching. Existing appearance tests exercise keyboard selection, focus return,
touch and sign-in persistence; the language menu test changes palette from another tab while the menu stays open.
Secondary-surface labels, queue metadata, permit disclaimers, payment confirmation metadata, the session footer,
hovered card descriptions and authenticator captions use `--ib-muted-on-surface-2`: it equals `--ib-muted` for
IB-Default and other modes, but raises Lagoon Light contrast on the secondary surface. QR codes intentionally retain
their white plate and dark modules for scan reliability. Additional-palette native select chevrons use the shared
secondary ink in normal mode and fall back to the native dropdown indicator under `forced-colors: active`;
IB-Default retains its existing SVG.

The route audit visits `/`, `/registered-shops`, `/security/sessions`, `/security/recovery`, `/audit`, `/payments`,
`/payments/review`, `/payments/refunds`, `/payments/refunds/:account/:request/approve`, `/payments/documents`,
`/reports/money`, `/attention/finance`, `/attention/access`, `/restrictions`, `/restrictions/reopening`,
`/coverage-exceptions`, `/accounts/:accountId/coverage-transfers`, `/accounts/:accountId/timeline`,
`/accounts/:accountId/coverage-exceptions`, `/accounts`, `/catalogue`, `/admin-users`, and `/admin-users/invite`.
It uses all relevant grants and checks rendered headings and shells in Lagoon Dark at both widths; it deliberately
returns 404 for non-session APIs, so this is route and error-state coverage, not populated workflow coverage.
Existing release fixtures separately populate reports and exercise finance/access handoffs, restrictions, reopening,
coverage reviews and device permits. The audit also opens `/auth/sign-in`, `/auth/recovery`, `/auth/bootstrap`,
`/auth/bootstrap/enrollment`, `/auth/invitation` and `/auth/mfa-enrollment` in Graphite Light using an unauthenticated
fixture. The wildcard route redirects to `/` and the session guard redirects unauthenticated protected routes to
sign-in. A support-only fixture confirms governance/catalogue navigation is hidden and their direct URLs show denial.
Navigation grants are defined by `console-navigation.ts`; each destination independently enforces its own capability.

For an IB-Default comparison, serve the immutable issue baseline and candidate on ports 4392 and 4391 and run
`bun tests/release/compare-ib-default.ts` from this directory. It compares computed colour, background, border and
font size on fixture-backed overview, menu, session detail and button in both modes and widths. Against baseline
`3e447cf994bfe64d743f1e271921e522ee51afd1`, all sampled properties matched. The semantic label correction changes
Lagoon Light only; it does not change IB-Default.
