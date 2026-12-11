# Admin Web (Provider Console)

Provider Console Angular app (`ADMIN`, package `intelibill-admin`) operating `/api/admin/**` on the [licensing service](../../backend/licensing/README.md). Architecture and proxy traps: [architecture_doc/architecture.md](architecture_doc/architecture.md). Cross-service local stack: [docs/licensing-rollout.md](../../../docs/licensing-rollout.md).

Run `bun run lint` from the repository root after `bun install --frozen-lockfile`. ESLint checks TypeScript and Angular templates. Stylelint checks CSS and SCSS. Warnings and unused exceptions fail the check. See [frontend checks](../../../scripts/quality/README.md).

## Commands

Run from `src/frontend/licensing` after `bun install` at the repository root (Bun only, never `npm` or `yarn`):

```bash
bun run start                 # dev server (no dev proxy configured in angular.json)
bun run build                 # production build into dist/ADMIN/browser
bun run test --watch=false    # Vitest unit specs
bun run audit:release         # build + Chromium Playwright release suite against dist/ADMIN/browser
```

Run the zero-dependency production Node proxy/static server test suite from the repository root:

```bash
node --test src/frontend/licensing/tests/server.test.mjs
```

## Production runtime (`server.mjs`)

| Variable | Default | Purpose |
|---|---|---|
| `PORT` | `4000` | Listening port (`127.0.0.1:4001` in local Docker `full` profile) |
| `API_ORIGIN` | required | Bare `http(s)` licensing API origin (no credentials, path, or query) |
| `ADMIN_PUBLIC_ORIGIN` | unset | Required public `Host` match when behind a private ingress (e.g. Azure Dev) |
| `ADMIN_WEB_ROOT` | `./browser` | Built static asset directory next to `server.mjs` |
