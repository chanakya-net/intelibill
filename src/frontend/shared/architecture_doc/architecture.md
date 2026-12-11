# Shared Web Packages Architecture

> Scope: `src/frontend/shared/` only (`@intelibill/api`, `@intelibill/ui`). For verification commands see the
> [README](../README.md); for app-specific usage see each app's own architecture doc.

## Purpose and licensing boundary

Merchant Web (`src/frontend/intelibill`) and Admin Web (`src/frontend/licensing`) are separate Angular applications
that compile these two private, source-only workspace packages directly into their own builds:

- **`@intelibill/api`** ([`api/src/index.ts`](../api/src/index.ts), [`api/package.json`](../api/package.json)): pure
  contract types, type guards, and injection tokens only (`@angular/core` is its sole peer dependency). It contains no
  `HttpClient` wrappers, stateful services, interceptors, or generated clients.
- **`@intelibill/ui`** ([`ui/src/index.ts`](../ui/src/index.ts), [`ui/package.json`](../ui/package.json)): standalone
  `OnPush` primitives over Spartan Brain (`@spartan-ng/brain`) and `@angular/cdk`, keyboard shortcut and command-palette
  infrastructure, zoned-instant formatting, `--ib-*` design tokens and `@layer` CSS kit families, and self-hosted fonts.
  Components accept all user-facing labels via inputs so the package remains translation-free. The lightweight
  `@intelibill/ui/theme` subpath ([`ui/src/theme/ib-theme.service.ts`](../ui/src/theme/ib-theme.service.ts)) lets root
  `app.config.ts` provide `IB_THEME_APP_ID` without pulling UI kit components into the initial bundle.

**Commercial UI library ban:** PrimeNG, `@primeuix/themes`, and PrimeIcons are permanently excluded from the workspace
because PrimeNG's commercial PrimeUI License is incompatible with `AGPL-3.0-only`.

## CSS cascade, dual style delivery and fonts

### Cascade layer contract

[`ui/styles/ui-kit-layer-order.css`](../ui/styles/ui-kit-layer-order.css) declares `@layer primeng, ib-base, ib-kit;`,
retaining the `primeng` placeholder slot so `ib-base` and `ib-kit` order **after** Tailwind's `utilities` layer:

`theme → base → primeng → properties → components → utilities → ib-base → ib-kit → unlayered component styles`

Shared `ib-*` kit rules in `@layer ib-kit` therefore override Tailwind utilities and `@layer ib-base` element resets
while losing cleanly to any unlayered component stylesheet. This cascade order is pinned by
[`ui-kit-cascade.spec.ts`](../../intelibill/tests/ui-audit/mock/ui-kit-cascade.spec.ts).

### Dual style delivery

- **Global sheets**: each app's `src/styles.css` imports `fonts.css`, `@angular/cdk/overlay-prebuilt.css`,
  `tailwindcss`, `tokens.css`, and `base.css` in that order so CDK-portaled Spartan overlays (`BrnDialog`,
  `BrnAlertDialog`, `BrnSheet`, `BrnPopover`) position and theme from first paint.
- **Kit style families**: Admin Web mounts `<ib-form-section-styles />`
  ([`FormSectionStylesComponent`](../ui/src/form-section-styles.component.ts), `ViewEncapsulation.None`) once in its
  root component to load the layer order and shared `ib-*.css` families; Merchant Web `@import`s each shared family
  from matching files under its own `shared/styles/ui-kit/` and delivers them via `UiKitStylesComponent` alongside
  merchant-only families.

### Fonts

`ui/fonts/` holds self-hosted WOFF2 files referenced by root-absolute `/fonts/…` URLs in `ui/styles/fonts.css`. Each
app's `angular.json` copies `node_modules/@intelibill/ui/fonts` to `fonts/` in build output and sets
`optimization.fonts: false` so external font rewriting/inlining stays off. Update `fonts.css` and
[`ui/fonts/LICENSE`](../ui/fonts/LICENSE) together whenever font files change.

## Workspace resolution and dependency rules

- **Three-place entry-point sync**: root `package.json` links `src/frontend/shared/*` via `workspace:*`, CSS imports
  resolve via `ui/package.json` `exports`, and TypeScript imports resolve directly to source via `compilerOptions.paths`
  in both apps' `tsconfig.json`. Package `exports` and both `tsconfig.json` `paths` blocks must stay identical.
- **Direction and `peerDependencies` only**: apps depend on shared; shared packages never import from either app or
  from each other, and declare `peerDependencies` only (no `dependencies` or `devDependencies` — see
  [`api/package.json`](../api/package.json) and [`ui/package.json`](../ui/package.json)).
- **Automated enforcement**: [`web-workspace.spec.ts`](../../intelibill/scripts/tests/web-workspace.spec.ts) asserts
  that both apps and both shared packages resolve one shared `@angular/core` installation, satisfy all declared peer
  ranges, never depend on or import `inventory`, `@angular/service-worker`, `@ngrx/*`, `@microsoft/signalr`, or
  `@zxing/*`, and never resolve any shared `src/**/*.ts` import into `src/frontend/intelibill` or
  `src/frontend/licensing`.

## What must not go into shared

- Code or styles used by only one app (merchant-only kit sheets and admin `--adm-*` aliases stay in their apps).
- App state, routing, `HttpClient` services, interceptors, or guards (`SESSION_PORT` is an interface token only).
- Merchant-only runtime concerns (NgRx, service worker, SignalR, barcode scanning).
- Translation dictionaries or hardcoded user-facing copy.
- Unlayered kit rules or kit classes missing the `ib-` prefix (breaks the cascade contract across both apps).
- Token edits that regress WCAG AA contrast in Light, Dark (`[data-theme='dark']`), or `@media print`.

## Theme and palette architecture

- **Screen-scoped palettes and print safety**: palette token overrides in
  [`ui/styles/tokens.css`](../ui/styles/tokens.css) sit inside `@media screen` so `@media print` always renders fixed
  light-paper ink. `--ib-muted-on-surface-2` equals `--ib-muted` everywhere except Lagoon Light, where it lifts
  secondary-surface muted labels above 4.5:1 contrast without altering `--ib-muted`.
- **Storage isolation and cross-tab sync**: `IbThemeService` stores brightness mode (`system | light | dark`) under
  `intelibill.theme.v1` and, only when `IB_THEME_APP_ID` (`'merchant' | 'licensing'`) is provided, stores the active
  palette under `intelibill.<app>.palette.v1`. Unreadable or invalid values fall back to `ib-default` and `system`,
  write failures retain the in-memory selection, and `storage` listeners reconcile against live `localStorage` without
  writing received values back.
- **Pre-paint bootstrap cache rule**: both apps' `src/index.html` run the classic script
  [`ui/bootstrap/ib-theme-startup.v1.js`](../ui/bootstrap/ib-theme-startup.v1.js) before Angular boots so
  `data-theme`, `data-palette`, `.dark`, `color-scheme`, and `<meta name="theme-color">` match `IbThemeService` from the
  first frame. **Bump the script's filename and update both apps' `angular.json` asset copies and `index.html`
  references whenever changing its contents** so cached clients load the new script.

## Verifying a change

1. Run `bun run build && bun run test --watch=false` in both `src/frontend/intelibill` (which includes
   `web-workspace.spec.ts`) and `src/frontend/licensing`.
2. After `ui/styles/` edits, run `bun run audit:styles:duplicates` in `src/frontend/intelibill` (checked against
   [`scripts/audit-duplicate-styles.ceiling.json`](../../intelibill/scripts/audit-duplicate-styles.ceiling.json)).
3. After cascade or layer edits, run
   [`ui-kit-cascade.spec.ts`](../../intelibill/tests/ui-audit/mock/ui-kit-cascade.spec.ts).
