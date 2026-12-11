# Frontend checks

Run from the repository root with the Node runtime supported by the merchant app.

```sh
bun install --frozen-lockfile
bun run lint
node --test scripts/quality/*.test.mjs
```

The check covers both apps, shared packages and licensing browser fixtures. It reads tracked and non-ignored new files from Git. Dependencies, generated source headers, generated filenames and output directories are excluded. Keep source features such as billing coverage in scope.

ESLint checks TypeScript, inline Angular templates and external templates. Stylelint checks CSS and SCSS. TypeScript checks Playwright specs, their fixtures and the licensing browser harness against the workspace contracts. See [the limits](scope.mjs) for file length, function length, parameter count, nesting and non-URL line length. Angular enforces the production bundle and component style budgets in each application build.

Prefer extracting a cohesive helper. If changing a block would alter behavior, name the specific rule in a local exception and explain the behavior it preserves. Re-run the check after removing or changing the affected code. Unused directives fail the check.
