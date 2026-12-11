# Shared Backend Libraries

Three `net11.0` class libraries compiled into both the [merchant API](../intelibill/architecture_doc/architecture.md)
and the [licensing service](../licensing/architecture_doc/architecture.md): the wire contracts between the two
services, the credential and service-assertion primitives, and the web-host building blocks for safe errors,
logging, tracing and outbox delivery. They are not deployable and have no solution of their own.

Design, key types, invariants and consumer wiring: [architecture_doc/architecture.md](architecture_doc/architecture.md).

Checkout quotes carry the frozen old price, unused credit and new full price when a customer switches a paid plan or billing cycle.

## Layout

| Path | Purpose |
|---|---|
| `Intelibill.Shared.Contracts/V1/` | Versioned DTOs, paths, limits and validation shared by both services (`*V1` types). |
| `Intelibill.Shared.Security/` | Password hashing, opaque tokens, signed service assertions, entitlement transport options. |
| `Intelibill.Shared.Web/` | Safe errors and logging, span scrubbing, private integration requests, PostgreSQL persistence primitives, the leased HTTP outbox, the shared Wolverine setup. |
| `../../../tests/backend/shared/` | The two consumer regression test projects, plus helper source files linked into the merchant and licensing test projects. |

## Build

All three backend solutions list the shared projects, so any of them builds them:

```bash
dotnet build Intelibill.slnx                                    # repository root: all backends, shared, all tests
dotnet build src/backend/intelibill/Intelibill.slnx            # merchant backend + shared
dotnet build src/backend/licensing/Intelibill.Licensing.slnx   # licensing service + shared
```

## Test

The libraries have no separate test projects; they are tested in the consumer regression projects. PostgreSQL
persistence tests in `SafeDiagnosticsConsumerRegressionTests` use a separate Testcontainers database and cover
row-lock tags, contention, tracked-row refresh (including `xmin`), transaction-local settings, advisory locks and
nested timeout restoration. The two regression projects
need Docker, start the real merchant and licensing APIs, and are in the root `Intelibill.slnx` only. CI runs them
whenever it runs a backend suite.

```bash
dotnet test tests/backend/shared/SafeDiagnosticsConsumerRegressionTests   # Shared.Web: errors, log sinks, spans
dotnet test tests/backend/shared/SharedSecurityConsumerRegressionTests   # Shared.Security / Contracts: hashing, tokens, boundaries
```

Consumer test factories compile handlers at run time in cold builds, including under Testing. Set
`INTEGRATION_TEST_PREGENERATED_HANDLERS=1` only when the API assemblies were built with generated handlers.
This test-only override does not change the production host's missing-handler refusal.

The merchant API unit tests (`Logging/` and `Middleware/ExceptionHandlingMiddlewareTests.cs` in
`Intelibill.Api.Unit.Tests`) also cover `Shared.Web` types.

## Rules for changing these libraries

- Every change affects both services. Build the root `Intelibill.slnx` and run both consumer
  regression projects; then run the targeted merchant and licensing suites for the touched seam.
- Keep the dependency rules in the architecture doc. They are asserted by
  `BuildBoundaryTests` and `SharedWeb_HasNoApplicationLayerDependency`: no shared project may
  reference a merchant or licensing project, and `Contracts` / `Security` take no ASP.NET Core or
  EF Core dependency.
- `Contracts/V1` types are the wire format between two separately deployed services. Do not change
  the shape, JSON names, paths or limits of an existing `V1` type in a way one side would reject.
- Never weaken the redaction, safe-error or assertion-verification behaviour to make a log or
  response more informative; see the invariants in the architecture doc.
- Adding a shared project means adding it to all three `.slnx` files and to the restore `COPY`
  lines of the `Dockerfile` and `Dockerfile.migrate` of both backends.

The shared Wolverine setup uses the built-in message-failure log-level policy: detailed handler logs and exception
span events are suppressed, while queued error-queue summaries still pass through redaction. Handlers compile at run
time only in Development; every other environment requires pre-generated code in its own API assembly.

## PostgreSQL persistence primitives

`Intelibill.Shared.Web.Persistence` provides `.ForUpdate()`, `.ForNoKeyUpdate()`, `.ForShare()` and `.ForUpdateSkipLocked()` query tags.
Register `RowLockCommandInterceptor` on the consuming context before using them; without registration they are
only EF query tags, not locks. Run tagged queries in an explicit transaction, on simple base-table SELECTs without
includes, split queries, aggregates, DISTINCT, grouping or set operations. Keep each acquisition at the call site
in the operation's existing lock order. `LockSingleOrDefaultAsync` / `LockListAsync` accept the owning context and
refresh previously tracked instances after acquiring the lock; they discard stale unsaved values deliberately.

`EnterLockBudgetAsync` returns an async-disposable nested timeout scope. It does not own savepoints or recover
transactions: callers still roll back failed transactions or their own savepoints. `SetLocalConfigAsync` /
`SetLocalConfigsAsync` and the advisory-lock helpers require an explicit transaction and parameterize all inputs.
Batch settings send parallel text arrays in one round trip; never depend on assignment order between settings.
Both consumer contexts register the row-lock interceptor; merchant registration places it before tenant-context
injection. These helpers introduce no migrations.


### Scalar and function query persistence

`SingleValueQuery.Select` builds a typed EF expression over one inline, explicitly ordered value. It
projects a mapped scalar function once without reading a tenant or system table, adding a schema object,
or embedding SQL. Explicit ordering avoids relying on the pinned provider's synthetic collection ordinal.
The shared PostgreSQL regression suite checks real execution, parameterization, nulls and cancellation.
`DatabaseLockTimeouts.ReadLockTimeoutAsync` also supports callers whose savepoint and restoration order
must remain explicit; `EnterLockBudgetAsync` owns neither their savepoint nor their transaction.

`StatementWriteContextTests` covers statement-local inserts without flushing caller tracking, invoking caller
SaveChanges interceptors, owning the connection/transaction, or introducing recovery savepoints. The context
is for explicit SQL-only record writes with existing audit exclusions, not a replacement unit of work.

`DatabaseTransactionModes` retains explicit transaction ownership for read-only mode and immediate deferred-constraint
checks. Timestamp session settings use PostgreSQL's original `timestamptz::text` representation, not a client formatter.
`PostgresJsonFunctions` maps native JSONB extraction and casts for existing string-backed columns; JSON parameters
are explicitly cast to JSONB, and root serialization remains PostgreSQL's JSONB-to-text conversion. SQL NULL,
JSON null and missing keys retain their different meanings. Typed `ToJson()` entities remain the preferred mapping
for domain-owned JSON documents.

The row-lock interceptor also validates query compilation: aggregates/existence checks, joins, includes, grouping,
set operations and nested lock tags are refused rather than appearing to lock the intended row. Lock tags found
after prepended SQL fail loudly; quoted values and block comments cannot impersonate a reserved query tag.

Register the stateless `RowLockCommandInterceptor.Instance` consistently: query-compilation interceptors are
EF singleton services, so creating a new instance for each context defeats EF's internal provider cache.
