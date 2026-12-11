# Anti-Accretion and Review Rules

These rules apply to every change alongside `.agents/rules/maintainability.md`. Keep this file under
12,000 characters (`scripts/agents/check-agent-rules.sh`).

**Goal:** Ship the smallest *clear* diff that does the job. Remove moving parts instead of bolting on
plumbing, never by trading away clarity, type safety, edge-case correctness or repository invariants.

**Hard vetoes:** No simplification or cut may break `.agents/rules/maintainability.md` (line, method,
file, nesting and dependency limits; top-level locks and transactions; error catalogues; refactor commit
separation; leaving classes separate when lock, write, error or rounding order differs) or the security
and layering invariants in `AGENTS.md`.

## 1. Anti-accretion rules (while writing)

- **Code behaviour is the truth.** READMEs, docs, comments and commit messages are testimony. Verify
  upstream guarantees, schemas and invariants against actual code before adding or removing checks.
- **Reframe to delete plumbing.** When a change starts growing private helpers, lookup maps or cleanup
  loops, look one level outward at callers and data shapes. Ask what single change to an input type,
  data structure or call boundary makes the downstream plumbing unnecessary.
- **Use the right data representation.** Do not flatten structured objects into ad-hoc composite string
  keys, deep-clone structures just to inspect or mutate a copy, or keep parallel arrays/maps in sync
  when typed keys, direct references or a single traversal answer the query directly.
- **No intra-layer round-trips or string re-parsing.** Do not convert `TypeA -> TypeB -> TypeA` across
  helper boundaries inside the same layer, or serialise structured data to strings only to split, slice
  or regex-match it downstream. Cross-layer DTO/domain mappings (`Api <-> Application <-> Domain`) are
  required boundaries, not redundant conversions.
- **No multi-pass build-then-clean loops.** Maintain invariants inline during construction, or filter
  once before emitting, instead of building a dirty result and repairing it in a second pass.
- **No single-caller procedural wrappers.** Pass-through wrappers are already banned
  (`.agents/rules/maintainability.md` §2); do not hide linear plumbing behind a chain of single-use
  helpers either. Extract named private steps only when they hold a cohesive
  sub-decision or are needed to stay within the 60-line and 3-nesting limits. In C#/.NET, prefer clear
  sequential `async` / `ErrorOr` early-return steps over clever LINQ chains that obscure error checks,
  lock order or decimal rounding.
- **No speculative abstractions.** Beyond the boolean flags and speculative interfaces that
  `.agents/rules/maintainability.md` §2 bans, reject config flags for one case, mini rule engines for
  two or three branches, and "just-in-case" retries or fallbacks.
- **Separate production callers from test-only shims.** In new feature code, do not widen a production
  signature, add a conversion shim or keep a fallback branch solely for synthetic unit-test fixtures;
  fix the test fixture instead. On behaviour-preserving refactors of existing code, follow
  `.agents/rules/maintainability.md`: never alter existing test assertions, arranged data or untouched
  callers. Removing a test-only shim that already exists (an optional dependency defaulted to `null`
  so tests can leave it out, say) changes behaviour: do it in its own commit, never inside a refactor.

## 2. Pre-finish review (risky or larger diffs)

- **When to run:** Before claiming done on any change touching concurrency, locks, transactions, RLS,
  licensing, GST or billing, whatever its size. Otherwise only for larger changes (roughly >200 changed
  lines, or new helpers/mappings). Skip for small, obvious edits.
- **Use fresh eyes:** Run the review in a **fresh read-only subagent** (read/search tools and read-only
  `git diff` / `git show` only) so the reviewer does not inherit author confirmation bias. When the
  tool does not support subagents, run the same read-only pass explicitly against `git diff`.
- **Review packet (4 fields):** Supply `TARGET` (what is under review), `INTENT` (what it tries to do
  and why), `ABANDONED` (approaches tried and dropped) and `OUT OF SCOPE`. Use `unknown` whenever a
  field is unknown; never invent a premise to make the packet look complete.
- **Two lenses:**
  1. **Red-team (premise and failure modes):** Question the premise first (is this an XY problem?),
     then check failure modes, concurrency/lock/transaction hazards, security/RLS regressions and
     over-engineering. Always emit **Residual risk** and **Could not verify** sections.
  2. **Accretion bounce (structural bloat):** Look one level outward from the diff (production vs test
     callers, upstream guarantees, existing domain structures). Group related bloat under the single
     reframing that deletes it, naming target lines, approximate cost and a concrete replacement. If
     the implementation is already direct and proportional, say *"Nothing to bounce."* Do not pad with
     stylistic nits.

## 3. Applying cuts (bounded verification)

- **Never cut on a red baseline.** Build and tests must be green before applying any simplification.
- **Verify each cut, cap at 1–2 rounds.** Apply a cut only when it deletes a moving part (helper, pass,
  intermediate map or redundant branch), stays readable (never code golf) and keeps
  `.agents/rules/maintainability.md` intact. Re-run the relevant build and tests after applying cuts;
  revert immediately if behaviour or clarity regresses.
- **Report findings plainly.** Do not soften red-team findings or drop **Residual risk** and
  **Could not verify** when reporting to the user.
