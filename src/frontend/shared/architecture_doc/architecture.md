# Shared Web Packages Architecture

> Scope: `src/frontend/shared/` only (`@intelibill/api`, `@intelibill/ui`). For commands see the [README](../README.md); for how each app uses these packages, see that app's own documentation.

## Purpose

The merchant web (`src/frontend/intelibill`) and the admin web (`src/frontend/licensing`) are separate Angular 22.3 applications. These two packages hold the code and styling both must agree on: the API error contract, the session port, the **Bazaar Ledger Helm · Palette A5 (Slate & Terracotta)** design system (`--ib-*` tokens, Light and Dark themes, self-hosted fonts, CSS kit families), keyboard shortcut and command-palette infrastructure, and shared standalone UI primitives built on **Spartan/UI (`@spartan-ng/brain` 1.11)**, `@angular/cdk` 22.3, Tailwind CSS 4.3, and `@lucide/angular`. Everything else stays in the app that owns it.

PrimeNG, `@primeuix/themes`, and PrimeIcons were completely removed from the web stack because PrimeNG 22+ moved to the commercial PrimeUI License, which is incompatible with `AGPL-3.0-only`.

Both packages are `private`, version `0.0.0`, and export TypeScript and CSS source directly. Nothing is compiled or bundled here; each app compiles the source as part of its own build.

## `@intelibill/api`

One entry point, `api/src/index.ts`. Every module is a type or a pure function with no HTTP, no state and no app imports; the only runtime dependency is `@angular/core` (for `InjectionToken` and `Signal`).

| Module | Exports | Role |
|---|---|---|
| `problem-details.ts` | `ProblemDetails`, `problemCode` | Shape of an API error body (`type`, `title`, `status`, `code`, `detail`, `traceId`, `errors`). `problemCode` returns `code`, else `title`, else `null`, and tolerates any input. |
| `session-port.ts` | `SESSION_PORT`, `SessionPort`, `SessionState` | Port for an app session: `state` (`'unauthenticated' \| 'authenticated'`) and `capabilities` as signals. The package defines the token only; an app provides the implementation (the admin app binds it in `app.config.ts`). |
| `entitlement-synchronization.ts` | `EntitlementSynchronization` | Read-only type for the entitlement synchronisation facts of `subscription-status-v1` (state, delivery, saved and applied account/shop revisions). |
| `refund-outcome.ts` | `RefundOutcome`, `validRefundOutcome` | Refund outcome type and a guard that checks an untyped row's `providerState`, `status`, `accessDisposition` and amounts are mutually consistent. |

There are no HTTP clients, services or generated API clients in this package. Each app owns its own `HttpClient` services, interceptors and feature models, and imports only these contract pieces.

## `@intelibill/ui`

### TypeScript surface

All TypeScript exports are served from the single `@intelibill/ui` entry point (`ui/src/index.ts`). The former `@intelibill/ui/theme` and `@intelibill/ui/confirmation-dialog` subpaths have been removed.

| Area | Exports | Role |
|---|---|---|
| Styles & Formatting | `FormSectionStylesComponent` (`ib-form-section-styles`), `formatZonedInstant`, `ZonedInstantComponent` (`ib-zoned-instant`) | `FormSectionStylesComponent` renders nothing; with `ViewEncapsulation.None` it loads the layer order and all six shared kit style families. `zoned-instant.ts` provides pure 24-hour zoned-instant formatting preserving sub-second precision in a caller-supplied locale and IANA zone (no translation keys; `@angular/core` only). |
| Theme | `IB_THEME_STORAGE_KEY`, `IbThemeService`, `IbThemeToggleComponent` | `IbThemeService` defaults to `'system'` (`prefers-color-scheme`), persists overrides (`'system' \| 'light' \| 'dark'`) in `localStorage` under `intelibill.theme.v1`, syncs across tabs via `storage` events, and applies `data-theme` on `<html>`. Each app's `index.html` mirrors this lookup synchronously before first paint to prevent a theme flash. |
| Shortcuts & Command Palette | `IbShortcutRegistryService`, `IbCommandPaletteComponent` (`ib-command-palette`), `IbShortcutsDialogComponent` (`ib-shortcuts-dialog`), `IbKbdComponent` (`ib-kbd`) | Central keyboard shortcut and command registry driving the `⌘K`/`Ctrl+K` command palette (backed by Spartan `BrnDialog` + `BrnCommand`), the `?` cheatsheet dialog (backed by `IbDialogComponent` / `BrnDialog`), and `<ib-kbd>` keycap badges. |
| Bazaar Ledger Helm UI Kit | `IbButtonDirective` (`BrnButton`), `IbDialogComponent` (`BrnDialog`), `IbConfirmService` / `IbConfirmHostComponent` (`BrnAlertDialog`), `IbSegmentedControlComponent` (`BrnToggleGroup`), `IbPageHeaderComponent`, `IbKpiStripComponent`, `IbCardComponent`, `IbTagComponent`, `IbEmptyStateComponent`, `IbErrorBannerComponent`, `IbPaginationComponent`, `IbDataTableComponent`, `IbToastService`, `IbToastHostComponent` | Standalone, `OnPush`, accessible Helm components built on Spartan/UI (`@spartan-ng/brain` 1.11), `@angular/cdk` 22.3, and `@lucide/angular`, styled via `--ib-*` tokens and `@layer ib-kit`. Copy/labels are passed via inputs so the package remains translation-free. |
| Spartan Brain Re-exports | `BrnAccordionImports`, `BrnAlertDialogImports`, `BrnButtonImports`, `BrnCollapsibleImports`, `BrnCommandImports`, `BrnDialogImports`, `BrnPopoverImports`, `BrnSeparatorImports`, `BrnSheetImports`, `BrnTabsImports`, `BrnToggleGroupImports` | Convenience re-exports of `@spartan-ng/brain` 1.11 primitive bundles. App-level shells and feature pages also import individual directives directly from `@spartan-ng/brain/<entry>` (for `BrnSheet`, `BrnPopover`, `BrnCollapsible`, `BrnTabs`) so Angular AOT resolves each symbol directly. |

### Spartan/UI Primitive Map Across Web Apps

| Spartan Brain Primitive (`@spartan-ng/brain` 1.11) | Consumers |
|---|---|
| `BrnButton` | `@intelibill/ui` `IbButtonDirective` (`hostDirectives`) |
| `BrnDialog` | `@intelibill/ui` `IbDialogComponent`, `IbShortcutsDialogComponent`, `IbCommandPaletteComponent` |
| `BrnAlertDialog` | `@intelibill/ui` `IbConfirmHostComponent` (`IbConfirmService`) |
| `BrnCommand` | `@intelibill/ui` `IbCommandPaletteComponent` |
| `BrnToggleGroup` | `@intelibill/ui` `IbSegmentedControlComponent` |
| `BrnSheet` | Merchant `MobileNavComponent`, Admin `App` mobile navigation drawer (`side="left"`) |
| `BrnPopover` | `@intelibill/ui` `IbAutocompleteComponent`, `IbRecordPickerComponent`; Merchant `ShellComponent` (shop switcher), `SidebarProfileMenuComponent`, `SalesExportToolbarComponent`; Admin `App` topbar language switcher |
| `BrnCollapsible` | Merchant `SidebarNavComponent` (nav sections), `BatchRowFormComponent` (batch details) |
| `BrnTabs` | Merchant `PhoneVerificationPageComponent` (verification channel tabs) |

### Stylesheets (`ui/styles/`, exported as `@intelibill/ui/styles/*`)

| File | Contents |
|---|---|
| `fonts.css` | `@font-face` rules for `Plus Jakarta Sans` (500–800) and `IBM Plex Sans` (400–700), each `src: url('/fonts/<file>.woff2')`. |
| `tokens.css` | Direction A — Bazaar Ledger · Palette A5 (Slate & Terracotta). Semantic `--ib-*` custom properties on `:root` (Light default, `color-scheme: light`) and `:root[data-theme='dark']` (Dark theme, `color-scheme: dark`), `@media print` rules forcing light paper ink, and backward-compatible `--app-*` aliases. |
| `base.css` | `box-sizing`, `html`/`body` defaults, and `h1`-`h6`/`p` resets inside `@layer ib-base`. |
| `ui-kit-layer-order.css` | The single statement `@layer primeng, ib-base, ib-kit;` (retains the `primeng` placeholder so `ib-base, ib-kit` sit after Tailwind's `utilities` layer). |
| `ib-page-heading.css`, `ib-panel.css`, `ib-form-section.css`, `ib-controls.css`, `ib-table.css`, `ib-overlays.css`, `ib-record-picker.css` | Shared UI kit style families. All rules sit in `@layer ib-kit` and use the `ib-` class prefix. |

Cascade contract (documented in `ui-kit-layer-order.css`): `theme, base, primeng, properties, components, utilities, ib-base, ib-kit`, then unlayered styles. A kit rule therefore beats Tailwind utilities and the element resets, and loses to any unlayered component style. The contract is pinned by a test in the merchant app (`src/frontend/intelibill/tests/ui-audit/mock/ui-kit-cascade.spec.ts`).

### How the apps consume styles

- **Global sheets.** Each app's `src/styles.css` imports, in this order: `fonts.css`, `@angular/cdk/overlay-prebuilt.css`, `tailwindcss`, `tokens.css`, `base.css`. These ship with the first load so CDK-portaled Spartan overlays (`BrnDialog`, `BrnAlertDialog`, `BrnSheet`, `BrnPopover`) position and theme cleanly. An app may add its own aliases or tokens after them (the admin app maps `--adm-*` onto `--ib-*`).
- **Kit families.** Two delivery routes exist for the same files:
  - the admin app renders `<ib-form-section-styles />` in its root component;
  - the merchant app `@import`s each shared family from a file of the same name in its own `shared/styles/ui-kit/` and delivers them with `UiKitStylesComponent`, alongside families that exist only in the merchant app.
- The kit families reference `--ib-*` (and legacy `--app-*`) tokens, so `tokens.css` must be loaded globally by any app that uses them.

### Fonts

`ui/fonts/` holds self-hosted WOFF2 files for `Plus Jakarta Sans` (500–800) and `IBM Plex Sans` (400–700), plus a `LICENSE` (SIL OFL 1.1). The folder is not exported by the package. Each app's `angular.json` copies `node_modules/@intelibill/ui/fonts` to the `fonts/` output folder, which makes the root-absolute `/fonts/…` URLs in `fonts.css` resolve. Both apps set `optimization.fonts` to `false`. Adding or renaming a font file means updating `fonts.css` and `LICENSE` together.

## Resolution

| Kind | Mechanism |
|---|---|
| Package linking | Root `package.json` workspaces (`src/frontend/shared/*`), `workspace:*` dependencies in both apps, one root `bun.lock`. |
| TypeScript | `compilerOptions.paths` in each app's `tsconfig.json` maps `@intelibill/api` and `@intelibill/ui` to their source `index.ts` files. |
| CSS | `@import '@intelibill/ui/styles/<file>.css'`, resolved through the package `exports` map. |
| Fonts | `angular.json` asset copy (`node_modules/@intelibill/ui/fonts` → `fonts`) in each app. |

The `exports` map and the two `paths` blocks are three copies of the same list of TypeScript entry points and must stay identical.

## Dependency rules

- **Direction.** Apps depend on shared; shared depends on neither app. `@intelibill/api` and `@intelibill/ui` do not import each other.
- **Peer dependencies only.** `@intelibill/api` declares `@angular/core`; `@intelibill/ui` declares `@angular/cdk`, `@angular/common`, `@angular/core`, `@lucide/angular`, `@spartan-ng/brain`, and `tslib`. Neither has `dependencies` or `devDependencies`; the versions come from the apps.
- **Enforced by** `src/frontend/intelibill/scripts/tests/web-workspace.spec.ts` (run with `bun test`, as part of the merchant app's full test run):
  - both apps and both shared packages resolve the same single installed `@angular/core` (`22.3.0`);
  - every shared peer range is satisfied by the installed version, and both apps resolve that same installation;
  - no shared manifest dependency or import specifier matches `inventory`, `@angular/service-worker`, `@ngrx/*`, `@microsoft/signalr` or `@zxing/*`;
  - no import in `src/**/*.ts` of a shared package resolves into `src/frontend/intelibill` or `src/frontend/licensing`.

## What must not go into shared

- Anything used by only one app. The merchant-only kit families and the admin-only `--adm-*` aliases live in their apps for this reason.
- App state, routing, HTTP services, interceptors or guards. `@intelibill/api` carries contracts; the session is a port, not an implementation.
- Merchant runtime concerns: NgRx, the service worker, SignalR, barcode scanning (rejected by the test above).
- Translations. The packages contain no i18n keys or user-facing copy.
- Unlayered kit rules, or kit classes without the `ib-` prefix: either breaks the cascade contract for both apps.
- Token changes that break WCAG AA contrast in Light, Dark (`[data-theme='dark']`), or `@media print` across either app.

## Verifying a change

There is nothing to build or test inside `src/frontend/shared/`. A change is verified by building and testing both consumers:

1. `bun run build` and `bun run test --watch=false` in `src/frontend/intelibill` (the full run includes `web-workspace.spec.ts`).
2. `bun run build` and `bun run test --watch=false` in `src/frontend/licensing`.
3. For `ui/styles/` changes, `bun run audit:styles:duplicates` in `src/frontend/intelibill` (it resolves custom properties against `ui/styles/tokens.css`; ceiling is `17`).
4. For cascade or layer changes, the merchant UI audit spec named above.

CI: `.github/workflows/deploy.yml` lists `src/frontend/shared/**` among its trigger paths and builds and tests both web apps.

## References

- [README](../README.md)
- [Merchant web architecture](../../intelibill/architecture_doc/architecture.md) — § Shared Styles describes the merchant UI kit delivery.

## Record picker

Opening the control loads the first page with an empty query. Changing the query cancels the previous read. Continuations preserve earlier options and deduplicate by ID. The consumer supplies its authorization and parent scope. A scope change closes the picker and discards the cached label and rows. Enabling exact-value resolution lets a route populated with an ID obtain its authorized label through the same lookup. The component retains state in memory for its lifetime.

A changed `refreshVersion` repeats the current filtered lookup through the loaded page depth. The open state and existing row focus are preserved. If the focused option disappears, focus returns to the filter. A closed picker can revalidate its selected label without opening. The `resolved` event lets the host update or clear a selection without firing a user selection action.
