# Shared Web Packages Architecture

Scope: `src/frontend/shared/` (`@intelibill/api`, `@intelibill/ui`). Verification commands: [README](../README.md).

## Non-obvious boundaries and traps

- **Commercial UI library ban**: PrimeNG, `@primeuix/themes`, and PrimeIcons are permanently banned across the workspace because PrimeNG's commercial PrimeUI License is incompatible with `AGPL-3.0-only`.
- **CSS `@layer` placeholder trap**: [`ui/styles/ui-kit-layer-order.css`](../ui/styles/ui-kit-layer-order.css) declares `@layer primeng, ib-base, ib-kit;`, intentionally keeping the unused `primeng` slot so `ib-base` and `ib-kit` order **after** Tailwind's `utilities` layer while losing to unlayered component styles (pinned by [`ui-kit-cascade.spec.ts`](../../intelibill/tests/ui-audit/mock/ui-kit-cascade.spec.ts)). Every shared kit rule must stay layered and `ib-`-prefixed.
- **Three-place entry-point sync**: shared packages are compiled from source by both apps, declare `peerDependencies` only, and must never import from either app or merchant-only libraries (`@ngrx/*`, `@angular/service-worker`, `@microsoft/signalr`, `@zxing/*`, enforced by [`web-workspace.spec.ts`](../../intelibill/scripts/tests/web-workspace.spec.ts)). Keep every subpath synchronized across the package's `exports` map and `compilerOptions.paths` in both apps' `tsconfig.json` (`@intelibill/ui/theme` stays isolated so root `app.config.ts` does not pull UI kit components into initial bundles).
- **Pre-paint bootstrap cache trap**: both apps' `src/index.html` execute [`ui/bootstrap/ib-theme-startup.v1.js`](../ui/bootstrap/ib-theme-startup.v1.js) before Angular boots. **Bump its versioned filename and update both apps' `angular.json` asset copies and `index.html` references whenever editing it** so cached browsers fetch the change.
- **Print & font rules**: palette token overrides in [`ui/styles/tokens.css`](../ui/styles/tokens.css) stay inside `@media screen` so `@media print` always renders light-paper ink (`--ib-muted-on-surface-2` lifts Lagoon Light secondary-surface contrast). Update `ui/styles/fonts.css` and [`ui/fonts/LICENSE`](../ui/fonts/LICENSE) together whenever self-hosted WOFF2 files change.
