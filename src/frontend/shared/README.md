# Shared web workspace packages

Two private Bun workspace packages consumed by both Angular apps: the merchant web (`src/frontend/intelibill`) and the admin web (`src/frontend/licensing`). They are source-only: no build step, no published artefact, no scripts of their own.

| Package | Path | Contents |
|---|---|---|
| `@intelibill/api` | `api/` | API contract types and small pure helpers shared by both apps |
| `@intelibill/ui` | `ui/` | Bazaar Ledger Helm (Palette A5) UI kit over Spartan/UI (`@spartan-ng/brain` 1.11) + `@angular/cdk` 22.3 + Tailwind CSS 4.3, design tokens, Light/Dark themes, keyboard shortcuts, global stylesheets, self-hosted fonts |

## Exports

`@intelibill/api` (`api/src/index.ts`, the only entry point):

- `ProblemDetails`, `problemCode(body)` — the API error body shape and its machine code (`code`, falling back to `title`).
- `SESSION_PORT`, `SessionPort`, `SessionState` — injection token and interface for an app's session (state and capabilities as signals).
- `EntitlementSynchronization` — type for the entitlement synchronisation facts of `subscription-status-v1`.
- `RefundOutcome`, `validRefundOutcome(row)` — refund outcome type and its consistency check.
- `ExportJobDto`, `ExportJobKind`, `ExportJobState`, `CreateExportJobRequest`, `ExportJobListResponse`, `ExportJobListQuery`, and per-kind export parameter types including `AuditSearchExportJobParameters` (`export-job.ts`) — async background export job contract types.
- `AuditEventDto`, `AuditEventActorDto`, `AuditEventEntityDto`, `AuditEventChangeDto`, `ListAuditEventsResponse`, `ListAuditEventsQuery` (`audit.ts`) — merchant audit trail read contract types.

`@intelibill/ui` (`ui/package.json` `exports`):

| Import | File | Provides |
|---|---|---|
| `@intelibill/ui` | `ui/src/index.ts` | **Core**: `FormSectionStylesComponent`, `formatZonedInstant`, `ZonedInstantComponent`. **Theme**: `IB_DEFAULT_PALETTE`, `IB_PALETTES`, `IB_THEME_APP_ID`, `IB_THEME_STORAGE_KEY`, `ibPaletteStorageKey`, `IbThemeService`, `IbThemeToggleComponent`. **Shortcuts**: `IbShortcutRegistryService`, `IbKbdComponent`, `IbCommandPaletteComponent` (`BrnDialog` + `BrnCommand`), `IbShortcutsDialogComponent` (`BrnDialog`). **Bazaar Ledger Helm UI kit**: `IbButtonDirective` (`BrnButton`), `IbPageHeaderComponent`, `IbKpiStripComponent`, `IbCardComponent`, `IbTagComponent`, `IbEmptyStateComponent`, `IbErrorBannerComponent`, `IbDialogComponent` (`BrnDialog`), `IbConfirmService`, `IbConfirmHostComponent` (`BrnAlertDialog`), `IbSegmentedControlComponent` (`BrnToggleGroup`), `IbSelectComponent` (`BrnSelect`), `IbPaginationComponent`, `IbPeriodPickerComponent`, `IbDataTableComponent`, `IbToastService`, `IbToastAction`, `IbToastHostComponent`. **Spartan Brain re-exports**: `BrnAccordionImports`, `BrnAlertDialogImports`, `BrnButtonImports`, `BrnCollapsibleImports`, `BrnCommandImports`, `BrnDialogImports`, `BrnPopoverImports`, `BrnSeparatorImports`, `BrnSheetImports`, `BrnTabsImports`, `BrnToggleGroupImports`. |
| `@intelibill/ui/theme` | `ui/src/theme/ib-theme.service.ts` | Lightweight theme-only entry point (`IB_DEFAULT_PALETTE`, `IB_PALETTES`, `IB_THEME_APP_ID`, `IB_THEME_STORAGE_KEY`, `ibPaletteStorageKey`, `IbThemeService`) for root `app.config.ts` registration without pulling UI kit components into the initial bundle. |
| `@intelibill/ui/styles/*` | `ui/styles/*` | `fonts.css`, `tokens.css`, `base.css`, `ui-kit-layer-order.css`, `ib-page-heading.css`, `ib-panel.css`, `ib-form-section.css`, `ib-controls.css`, `ib-table.css`, `ib-select-panel.css`, `ib-overlays.css` |

`@intelibill/ui/confirmation-dialog` was removed when PrimeNG, `@primeuix/themes`, and PrimeIcons were removed from the web stack; `@intelibill/ui/theme` now exposes the shared theme service and palette contract directly.

`ui/fonts/` (`Plus Jakarta Sans` 500–800 and `IBM Plex Sans` 400–700 WOFF2 files, plus `LICENSE`) is not a package export; each app copies it as a build asset.

## How the apps resolve them

- The root `package.json` lists `src/frontend/shared/*` as workspaces; both apps depend on the packages as `workspace:*`, and the single root `bun.lock` records them. `bun install` (run at the repository root or in an app) links them into each app's `node_modules/@intelibill/`.
- TypeScript imports go through `paths` in each app's `tsconfig.json`, which map the two TypeScript entry points (`@intelibill/api` and `@intelibill/ui`) straight to the source files, so each app's own Angular build and test builder compile them.
- CSS `@import '@intelibill/ui/styles/…'` resolves through the package `exports`.
- Fonts are copied by an `assets` entry in each app's `angular.json` (`node_modules/@intelibill/ui/fonts` to `fonts/`).
- Both app Dockerfiles copy the two `package.json` files before `bun install --frozen-lockfile` and then the whole `src/frontend/shared/` tree.

## Build and test

The packages have no `scripts`, no tests and no `tsconfig` of their own. They are verified only through the consuming apps (Bun `1.3.11`, never `npm` or `yarn`):

```bash
(cd src/frontend/intelibill && bun run build && bun run test --watch=false)
(cd src/frontend/licensing && bun run build && bun run test --watch=false)
```

The merchant full test run also executes `src/frontend/intelibill/scripts/tests/web-workspace.spec.ts`, which enforces the dependency rules for these packages. To run it alone: `(cd src/frontend/intelibill && bun run test --run scripts/tests/web-workspace.spec.ts)`.

The zoned instant formatter consistently uses Bengali digits for the supported `bn-IN` locale.

## Rules for changing them

- A change here changes both apps: build and test both before merging. The **Build** workflow (`.github/workflows/build.yml`) is triggered by `src/frontend/shared/**`.
- Add a new TypeScript entry point in three places: the package `exports`, and `paths` in both apps' `tsconfig.json`.
- Shared code must not import from either app or from merchant-only libraries; dependencies are declared as `peerDependencies` only. See the architecture document for the full list.
- After touching `ui/styles/`, run `(cd src/frontend/intelibill && bun run audit:styles:duplicates)`; the audit reads `ui/styles/tokens.css`.
- Keep `ui/fonts/LICENSE` in step with the font files.

## Documentation

- [Architecture](architecture_doc/architecture.md) — responsibilities, public surface, dependency rules, style and font delivery.
- [Merchant web architecture](../intelibill/architecture_doc/architecture.md) — how the merchant app delivers the UI kit (§ Shared Styles).

`IbRecordPickerComponent` in `@intelibill/ui` browses and filters paginated records. Supply the translated labels, a scope that identifies the active authority and parent, and a page loader returning choices with `id` and `label`. The `picked` event carries the selected choice.

`IbPeriodPickerComponent` (`ib-period-picker`) in `@intelibill/ui` selects fiscal months (`mode="month"`) or fiscal quarters (`mode="quarter"`, aligned Apr–Jun, Jul–Sep, Oct–Dec, Jan–Mar by default with `fiscalYearStartMonth = 4`). Pass `fiscalYear`, caller-formatted `yearLabel`, `monthLabels` (12 in fiscal order), `quarterLabels` (4), stepper labels, and optional `min`/`max` (`yyyy-MM`) bounds; the component emits `valueChange` (`yyyy-MM`, first month of the chosen period) and `yearChange` (`number`) and supports roving-tabindex arrow-key navigation across the grid.

`IbDataTableComponent` accepts a translated `scrollLabel` to enable a keyboard-focusable scrolling table
with sticky column headers and a footer outside the scrolling area. Custom tables can use
`ib-table-viewport` from the same kit. Page tables use `ib-table-viewport--fill`
to take the available height and can reserve room for tall headers with `--ib-table-min-block-size`.

Screens that receive live updates can bind `refreshVersion` to refresh an open record picker. A selected record can be revalidated through `resolveValue` and the `resolved` output.

## Theme palettes

`IbThemeService` supports five ordered palettes (`ib-default` IB-Default, `indigo-ink` Indigo Ink, `cobalt` Cobalt, `graphite` Graphite, `lagoon` Lagoon) alongside the shared brightness preference (`intelibill.theme.v1`). An app opts in by providing `IB_THEME_APP_ID` (`'merchant' | 'licensing'`), which persists its validated palette ID under `intelibill.<app>.palette.v1`, sets `html[data-palette]` alongside `html[data-theme]`, and syncs same-app tabs on `storage` events without writing received values back. Unconfigured consumers read and write no palette key and keep `<ib-theme-toggle>` in its mode-only cycle or segmented form. Consumers that opt in pass localized `paletteLabel` (and `appearanceLabel`/`modeLabel`) inputs to render the mode segmented control and compact five-swatch palette bar (`BrnToggleGroup`) inline (`mode="segmented"`) or inside a compact Spartan `BrnPopover` (`mode="cycle"`). Shared button rules in `ib-controls.css` bind `.ib-btn--primary:active` to `--ib-primary-active` and solid danger controls (`.ib-btn--danger`) to `--ib-danger-on-solid` and `--ib-danger-hover` so contrast stays AA-compliant in light and dark modes.

Both app entry documents load `ui/bootstrap/ib-theme-startup.v1.js` with their app identity. This
shared asset restores the palette and brightness before Angular starts. It uses the same fallback
choices as `IbThemeService`, which keeps the screen canvas, native controls and browser theme colour
aligned during live changes.
