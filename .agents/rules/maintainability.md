# Maintainability Rules

These rules apply to every change in this repository, by any agent or person. Numbers are limits, not
targets: smaller is better. If a rule cannot be met, say so in the PR description with the reason; do not
silently exceed it.

The repo-root `AGENTS.md` (also reachable as `CLAUDE.md` and `GEMINI.md`) carries the short version.

## 1. Shape of the code

- **One statement per line.** Never `var x = F(); if (x.IsError) return x.Errors;` on one line, and never
  two property or field declarations on one line.
- **Lines of 140 characters or fewer.** When a call, constructor or declaration wraps, put one argument or
  parameter per line. Break long conditions before `&&` / `||`, and method chains before each `.Method(`.
- **Methods of 60 lines or fewer; never more than 100.** A longer method becomes a short list of named
  steps. Name a step for what it decides or does (`ValidateInput`, `CalculateTotals`), not for how
  (`DoStep2`, `Helper`).
- **Source files of 400 lines or fewer** (tests, generated code and ORM mapping configurations excepted).
  Split by responsibility, not by line count.
- **No nesting deeper than three levels** inside a method. Use early returns and extracted steps.
- **Comments say why**: a constraint, a lock order, a reason something must not be reordered. Never
  restate what the code does. When code moves, its comments move with it.
- **No dead code**: no template leftovers, commented-out code, unused `using`/imports, unused parameters.
- **No generated or cache files in git** (build output, tool caches, generated code, coverage output). If a
  tool writes one, add it to `.gitignore` in the same change.

## 2. Dependencies and collaborators (backend)

- **Ten injected dependencies or fewer per class; never more than twelve.** Past that, move a cohesive
  piece of work, together with the dependencies only it needs, into a collaborator class.
- A collaborator has **one responsibility**, takes at least two dependencies away from its consumer (or
  one plus real logic), is `public sealed`, registered with the consumer's lifetime, and holds no state
  between calls.
- **No pass-through wrappers**: a method that only forwards to one other call is not a collaborator.
- **No facade over locks.** Lock acquisitions stay in the top-level method of the operation, in lock
  order, so the order can be read in one place. A method that takes a lock says so in its name
  (`LockAccountAndReserveAsync`).
- **Transactions, saves and their `try`/`catch`/`finally` stay in the top-level method.** A collaborator
  never begins, commits, rolls back or saves.
- Never give a class a name or method name that a framework uses for discovery (for example `*Handler`,
  `*Consumer`, `Handle`, `Consume`) unless it is meant to be discovered.
- **Do not merge two classes because they look alike.** Compare them statement by statement first. Merge
  only what is identical, or differs by at most two explicit parameters. Different write order, checks,
  error codes or lock placement means different behaviour: leave them apart.
- **No boolean-flag parameters that switch behaviour**, no speculative interfaces, no base classes
  introduced only to share a few lines.

## 3. Errors

- **Every error code is defined exactly once**, in its project's central error catalogue. Code
  `Group.Name` lives at `Errors.Group.Name`.
- **No inline error literals** (`Error.Validation("Code", "message")`) outside the catalogue. Reference
  the catalogue member.
- **One code, one kind, one message.** Before adding an error, search for the code. If it exists with
  another message or kind, reuse it or choose a new code; never return the same code with different text.
- **Check a result for failure before reading its value** (`IsError` before `.Value`), including results
  of domain factories. Reading the value of a failed result throws.
- Errors are results, not exceptions: no `throw` for an expected business refusal.

## 4. Database

- **No business logic in the database.** Business rules, state transitions, retry and lease policy,
  authorisation decisions, locks and writes live in application code, return catalogue errors, and run in
  the operation's transaction under its locks. Migrations may add tables, CHECK, UNIQUE, foreign key and
  exclusion constraints, indexes, row-level security policies and grants; prefer a constraint whenever one
  can express the rule.
- A **trigger** may only refuse UPDATE, DELETE or TRUNCATE of data that is already recorded and must not
  change. It may not validate a new row against other rows or tables, enforce a state machine or decide
  who may act, write to its own row or to another table, take locks, or read session settings, the clock
  or the current user.
- A **SQL function** may only read: a privileged entry point that checks its caller and then performs a
  scoped read, or a helper that a row-level security policy calls. It may not insert, update, delete, lock
  rows, or change settings beyond the read scope it switches on for its own call.
- When a schema policy test lists the allowed triggers and functions, add a name only for one that follows
  these rules, and say why in the PR description. Existing functions that break the rules are not a
  pattern to copy.

## 5. Layering

- Dependencies point inward: `Domain ← Application ← Infrastructure ← Api`. **Inner layers never name an
  ORM, database driver or other infrastructure type**, and their projects carry no reference to those
  packages.
- Recognise infrastructure failures (concurrency conflicts, write failures) through an abstraction the
  inner layer owns, not by catching infrastructure exception types.
- Keep catch clauses in their original order. When an exception filter combines tests, put the
  abstraction's classification first: `when (unitOfWork.IsWriteFailure(ex) && …)`.

## 6. Concurrency

- **Read the clock once per operation** and pass the value down. Two reads can land on different days
  around midnight.
- **Decide once, under the lock.** Do not evaluate a condition before taking a lock and again after it,
  unless the second evaluation is the one that is used and the first is only a cheap early refusal.

## 7. Web (Angular)

**Structure**

- Standalone components only; no NgModules. A component imports only what its own template uses.
- Feature code lives in its feature folder; cross-cutting services, guards and interceptors live in
  `core/`; reusable UI primitives live in the shared UI package. A feature never imports another
  feature's internals: move what both need to `core/` or the shared package.
- Feature routes are lazy-loaded (`loadComponent` / `loadChildren`).
- Split container and presentational components. A presentational component takes inputs, emits outputs,
  and never touches the store, HTTP or the router.

**Components**

- Every new component uses `ChangeDetectionStrategy.OnPush`.
- A component class is 300 lines or fewer. A template longer than about 40 lines goes in its own `.html`
  file; styles in their own file.
- New code uses `inject()`, `input()` / `output()` and the built-in control flow (`@if`, `@for`,
  `@switch`). Every `@for` tracks a stable identity (`track item.id`), not `$index`, unless the list never
  reorders.
- Templates hold no logic: no method calls other than signal reads, no chained conditions or arithmetic.
  Derive values with `computed()` or a pure pipe.

**State and async**

- Component-local UI state lives in signals. Shared or server state lives in the store; a component reads
  it through selectors and changes it through actions or a facade, never by copying it into its own fields.
- Derive with `computed()`. Use `effect()` only to reach outside Angular (storage, focus, a third-party
  widget), never to set another signal.
- No bare `.subscribe(` in components: use signals, the `async` pipe, `toSignal`, or
  `takeUntilDestroyed()`.
- HTTP calls live in services or store effects, through the shared API client, never in components.
  Cross-cutting HTTP concerns (auth, loading, errors) are interceptors, not wrappers around each call.

**Types, styling and text**

- No `any`, `@ts-ignore`, `eslint-disable` or non-null `!` without a one-line reason next to it. Type
  inputs, outputs and store state explicitly.
- Use the shared UI primitives and design tokens before writing a new one. No hard-coded colours, sizes or
  z-indexes; no style block copied from another component.
- Every user-visible string goes through the i18n layer, in every supported locale. Build sentences with
  translation parameters, never by concatenating translated fragments.
- No `innerHTML` or `bypassSecurityTrust*` without a reviewed reason next to it.
- Interactive elements are real buttons and links, every form control has a label, and every action works
  from the keyboard.

## 8. Tests

- Build the system under test through one helper per test class (`CreateSut()`), so a constructor change
  touches one place.
- Name tests, fixtures and scripts for the behaviour they check, never for a ticket, phase or slice code.
- A refactor never changes an assertion, an expectation, a test name or arranged data. If a test must
  change for a refactor to pass, the refactor changed behaviour.
- When a fake must behave like the real thing to reach a code path, share one helper for that behaviour
  instead of configuring it in each test.

## 9. Changes and commits

- **A behaviour-preserving change and a behaviour change never share a commit.** Reformatting, moving
  code and renaming go first, on their own.
- In a refactor, preserve exactly: the order of awaits, locks, reads and writes; every early return
  relative to side effects; transaction and `try`/`catch` scope; error codes and messages; the
  cancellation token passed to each call; query evaluation timing; decimal arithmetic and rounding order.
- **Leave the code you touch compliant.** When you change a method, class or component that breaks these
  rules, bring what you touch into line in the same PR: a refactor commit first, then the behaviour
  change. Clean up only the members you edit, plus anything a limit forces (a file pushed past 400 lines
  gets split). Do not tidy code you only read or call.
- If the clean-up would be larger than the change itself, or would touch locking, transactions or other
  code that tests do not cover, make the change only and list the remaining issues in the PR description.
- If you notice a bug while refactoring, report it; fix it in a separate change.
- Verify before claiming done: build with warnings as errors, the unit tests of every layer touched, and
  the integration tests for the area changed. A change to shared code (locking, transactions, dependency
  registration, persistence) runs the full integration suite.
- Update the project's `README.md` / `architecture_doc/` in the same change when structure changes.

## 10. Before you finish: checklist

1. Any line over 140 characters, or two statements on one line?
2. Any method over 60 lines, file over 400, nesting over three levels, class with more than 10 injected
   dependencies?
3. Any new inline error literal, or an error code that already exists with another message or kind?
4. Any result value read without a failure check before it?
5. Any infrastructure type named in an inner layer?
6. Any new trigger or SQL function, or a rule, write, lock or state transition put in SQL instead of code?
7. Any lock, save or transaction moved out of an operation's top-level method?
8. Web: any component without `OnPush` or over 300 lines, bare `.subscribe(`, logic in a template, HTTP
   in a component, unexplained `any` or `!`, hard-coded style value, or untranslated string?
9. Any unused `using`, dead code, template file, generated file, or test named for a ticket?
10. Does any method, class or component you changed still break a rule, without a note in the PR
    description?
11. Did a refactor commit change behaviour or a test assertion?
12. Build, unit tests and the right integration tests run, with the numbers stated?
