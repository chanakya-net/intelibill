# Shared Web Workspace Packages

Two source-only private Bun workspace packages consumed by both [Merchant Web](../intelibill/README.md) and
[Admin Web](../licensing/README.md). Neither package has its own build step, scripts, or published artifact; each app
compiles the TypeScript and CSS sources directly during its own build.

| Package | Entry points & manifest | Role |
|---|---|---|
| `@intelibill/api` | [`api/src/index.ts`](api/src/index.ts), [`api/package.json`](api/package.json) | Shared API error, session-port, entitlement, refund, audit, and export-job contracts and pure guards |
| `@intelibill/ui` | [`ui/src/index.ts`](ui/src/index.ts), [`ui/package.json`](ui/package.json) | Shared UI kit primitives, theme/palette service (`@intelibill/ui/theme`), shortcut/command-palette services, `@intelibill/ui/styles/*` CSS layers/tokens, and pre-paint bootstrap script |

Self-hosted font files in `ui/fonts/` (and [`ui/fonts/LICENSE`](ui/fonts/LICENSE)) are not package exports; each
consuming app copies them into `/fonts/` via its `angular.json` `assets` configuration.

## Build and test

Toolchain and peer-dependency versions live in the root [`package.json`](../../../package.json) and package manifests
(use Bun only, never `npm` or `yarn`). Verify changes by building and testing both consuming apps:

```bash
(cd src/frontend/intelibill && bun run build && bun run test --watch=false)
(cd src/frontend/licensing && bun run build && bun run test --watch=false)
```

Workspace dependency boundaries are enforced automatically during the Merchant test run by
[`web-workspace.spec.ts`](../intelibill/scripts/tests/web-workspace.spec.ts):

```bash
(cd src/frontend/intelibill && bun run test --run scripts/tests/web-workspace.spec.ts)
```

## Rules for changing them

- A change under `src/frontend/shared/**` triggers both web apps in `.github/workflows/build.yml`; build and test both
  apps locally before finishing.
- Keep every TypeScript entry point synchronized across all three locations: the package's `exports` map and
  `compilerOptions.paths` in both apps' `tsconfig.json`.
- Shared packages declare `peerDependencies` only and must never import from either app or merchant-only libraries.
- After editing `ui/styles/`, run `(cd src/frontend/intelibill && bun run audit:styles:duplicates)`.
- Keep [`ui/fonts/LICENSE`](ui/fonts/LICENSE) and `ui/styles/fonts.css` synchronized whenever font files change.

## Documentation

- [Shared Web Packages Architecture](architecture_doc/architecture.md) — licensing boundary, CSS cascade contract, dual
  style delivery, theme isolation, and workspace invariants.
- [Merchant Web Architecture](../intelibill/architecture_doc/architecture.md) — `§ Shared Styles` documents Merchant UI
  kit delivery.
