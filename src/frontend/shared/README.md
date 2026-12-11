# Shared Web Workspace Packages

Source-only Bun workspace packages (`@intelibill/api` and `@intelibill/ui`) compiled directly by [Merchant Web](../intelibill/README.md) and [Admin Web](../licensing/README.md). Boundaries, CSS layer order, and cache traps: [architecture_doc/architecture.md](architecture_doc/architecture.md).

Run `bun run lint` from the repository root after `bun install --frozen-lockfile`. ESLint checks TypeScript and Angular templates. Stylelint checks CSS and SCSS. Warnings and unused exceptions fail the check. See [frontend checks](../../../scripts/quality/README.md).

## Verify changes

A change under `src/frontend/shared/**` triggers both web apps in CI. Build and test both apps locally (Bun only, never `npm` or `yarn`):

```bash
(cd src/frontend/intelibill && bun run build && bun run test --watch=false)
(cd src/frontend/licensing && bun run build && bun run test --watch=false)

# Fast workspace dependency/peer boundary check:
(cd src/frontend/intelibill && bun run test --run scripts/tests/web-workspace.spec.ts)

# Required after editing ui/styles/:
(cd src/frontend/intelibill && bun run audit:styles:duplicates)
```
