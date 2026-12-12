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

## Combined maintainability report

Use a Git checkout with the .NET SDK selected by `global.json`, Node supported by the merchant app
and Bun selected by the root `package.json`. From the repository root run

```sh
bun install --frozen-lockfile
bun run audit:quality
```

Open `docs/reviews/maintainability.html` locally. The report is self-contained and ignored by Git.
Check the revision and generation time before using an older report. The command rebuilds the root
solution, reads compiler diagnostics and runs the same ESLint and Stylelint checks as `bun run lint`.
Run `bun run lint` separately for the browser TypeScript check. Normal builds and CI continue to
enforce their rules independently of this report.

Use **Status** to separate active findings from suppressions reported by Roslyn and ESLint.
Select **Files** or **Rules** to group the results, then choose a row to inspect the source locations.
The audit exits unsuccessfully on a failed build, an active error or a tooling failure. If compilation
fails, results may be partial. Check the build log and the list of uncompiled files in the report.

The audit includes tracked edits and new non-ignored files in the web check and in the solution's
backend and release fixture directories. Generated files and build outputs are excluded. EF migrations
paired with a designer file are excluded even if they contain hand edits. The report lists exclusions.
Diagnostics for the same shared source location are deduplicated across projects.

After a successful audit, run `node --test scripts/quality/verify-report.mjs` to verify coverage,
source locations and duplicate detection. The regular quality tests need no generated report.
