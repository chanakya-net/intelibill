# Shared Backend Libraries — Architecture

Scope: `src/backend/shared/` only. Consumers: [merchant backend](../../intelibill/architecture_doc/architecture.md) and [licensing service](../../licensing/architecture_doc/architecture.md).

## Dependency rules

- `Intelibill.Shared.Contracts` takes zero project or NuGet references; `Intelibill.Shared.Security` references only `Contracts` and `BCrypt.Net-Next`. Neither references `Microsoft.AspNetCore*` or `Microsoft.EntityFrameworkCore*`.
- `Intelibill.Shared.Web` references no `Intelibill.*` project at all (including `Contracts` and `Security`).
- Neither consumer's `Domain` layer references any shared library, and no shared project references a merchant or licensing assembly (`BuildBoundaryTests`, `SharedWeb_HasNoApplicationLayerDependency`).

## Contracts and security primitives

- **Wire contracts** (`Intelibill.Shared.Contracts.V1`): entitlement transport uses the strict `EntitlementSnapshotsV1.Json` serializer on both ends. Records carrying credentials or personal data override `ToString()` so default record formatting never leaks secrets. `BillingLookupsV1` binds the parent account in the signed URL path and the session/query in the signed body.
- **Assertions and credentials** (`Intelibill.Shared.Security`): `SignedServiceAssertion` signs and verifies `RS256` service-to-service calls across isolated purposes (`LicensingDelivery`, `MerchantEvents`, `ShopRegistrations`); `OpaqueTokenPrimitives` and `BcryptPasswordHashing` must remain format-compatible with existing stored hashes in both services.

## Web host, delivery, and persistence (`Intelibill.Shared.Web`)

### Error path

`ExceptionHandlingMiddleware` handles unhandled exceptions in three branches:
1. Caller disconnected before response start: returns `499` with no diagnostic and no body.
2. Response already started: writes allowlisted diagnostics (`SafeDiagnosticWriter`) and aborts the connection so a partial response is never trailed by a problem payload.
3. Otherwise: writes `application/problem+json` (`{type,title,status,code,traceId,errors?}`) via `SafeErrorFactory`:
   - FluentValidation `ValidationException` → `400 Validation.Failed` (field messages echoing attempted values are replaced with generic text)
   - `BadHttpRequestException` → its status, `Request.Invalid`
   - `ArgumentException` → `400 Request.Invalid`
   - Stale-row `DbUpdateConcurrencyException` → `409 Concurrency.Conflict`
   - `UnauthorizedAccessException` → `401 Auth.Unauthorized`
   - Everything else → `500 Internal.Unexpected` (`>= 500` logged as error; `< 500` as warning).

### Leased HTTP delivery

Consumers supply a `LeasedHttpOutbox` over their `DbContext` and an `ILeasedHttpDestination`; `LeasedHttpDeliveryPump.Register` wires the worker and named `HttpClient`. No database transaction spans an outbound HTTP call (claim lease → send → complete). Outbox tables and SQL functions live in each consumer's migrations.

### PostgreSQL persistence

Provider-neutral relational helpers for PostgreSQL locking, session state, and statement-scoped writes (each raw SQL primitive carries a `// Raw SQL reason:` justification):

- **Row locks (`RowLockQueryableExtensions` & `RowLockCommandInterceptor.Instance`)**: `.ForUpdate()`, `.ForNoKeyUpdate()`, `.ForShare()`, and `.ForUpdateSkipLocked()` emit fixed `TagWith` markers rewritten onto the outer `SELECT` (preserving `xmin` concurrency columns). Always register the singleton `RowLockCommandInterceptor.Instance` — query-compilation interceptors are EF singleton services, so creating a new instance per `DbContext` defeats EF's internal service-provider cache. Both query-compilation and command validation reject tagged queries outside an explicit transaction, non-`SELECT` commands, joins, includes/split queries, aggregates/existence terminals, `DISTINCT`, grouping, set operations, conflicting/nested lock tags, and lock tags appearing after prepended SQL (parsing PostgreSQL strings, identifiers, dollar-quoting, and nested block comments so placing this interceptor before tenant `set_config` prefixing turns misordering into an error rather than an unlocked query). `LockSingleOrDefaultAsync` and `LockListAsync` reload only previously tracked entities after locking, deliberately discarding stale unsaved values and refreshing concurrency tokens.
- **Scoped lock budgets (`EnterLockBudgetAsync`)**: reads the exact prior `lock_timeout` and restores it on uncancelled disposal (suppressing only SQLSTATE `25P02` on aborted transactions; savepoint and rollback ownership stays with the caller). `SetLockTimeoutAsync` and `ReadLockTimeoutAsync` remain available for explicit caller savepoint choreography.
- **Transaction-local settings, modes, and advisory locks**: `PostgresSessionSettings` (`set_config(..., true)`, single or order-independent unnested array batch; timestamps preserve PostgreSQL's `timestamptz::text` representation), `PostgresAdvisoryLocks` (bigint or `hashtextextended(key, 0)`), and `DatabaseTransactionModes` (`SetReadOnlyAsync`, `CheckDeferredConstraintsAsync`) all require an explicit transaction so pooled connections never retain session state.
- **Scalar/void function roots (`SingleValueQuery`)**: supplies an immutable, explicitly ordered one-row inline EF query expression without reading an application table or compiling client delegates. Used for native `HasDbFunction` scalar calls and `function(...) IS NULL` void-function projections while keeping execution and transaction ownership on the caller's context.
- **Statement-local inserts (`StatementWriteContext`)**: shares the owner context's open connection, model, transaction ID, and command interceptors without owning the connection or transaction, disabling implicit transactions and automatic savepoints, and rethrowing `DbException` unwrapped so SQLSTATE classifications stay intact. Used to insert a single `ExcludeFromMigrations` SQL-only record at its original write site without flushing pending domain entities or firing staged `SaveChanges` audits on the owner context. Never widen `INSERT`-only runtime grants to satisfy `RETURNING`; supply matching constant defaults with `ValueGeneratedNever` or keep a justified raw insert.
- **Native JSONB extraction (`PostgresJsonFunctions`)**: translates server-side `jsonb` casts and path/scalar extractions over string-backed JSON columns, preserving distinct SQL `NULL`, JSON `null`, and missing-key semantics.

### Messaging

`AddInteliBillWolverine(applicationAssembly, configureHost)` configures manual extension discovery, `ServiceLocationPolicy.AllowedButWarn`, FluentValidation middleware for explicitly registered validators, and `TypeLoadMode.Static` outside `Development` (failing startup if pre-generated handlers are missing). It disables Wolverine's detailed handler failure logs and exception span events (queued error summaries still pass through `LogEventRedactor`), adds no transport or durable store, and takes `applicationAssembly` explicitly because Wolverine otherwise infers and caches the first caller's assembly process-wide. Each API host references `WolverineFx.RuntimeCompilation` directly.

## Consumer wiring

Every consuming host must:
1. Register `AddSafeErrorHandling()` and `UseMiddleware<ExceptionHandlingMiddleware>()`.
2. Route all Serilog sinks (host exporters and DI `ILogEventSink` registrations) through `WriteToRedactedSinks` with `LogEventRedactor`.
3. Add `SafeSpanProcessor` to its OpenTelemetry tracing pipeline before any exporter.
4. Register `AddDatabaseLockTimeouts`, `BcryptPasswordHashing`, and `OpaqueTokenPrimitives` as singletons.
5. Read every internal service-to-service `POST` via `PrivateIntegrationRequest.ReadAsync`.

## Security invariants

- **Redaction backstop (`LogEventRedactor` & `SafeSpanProcessor`)**: callers must never log secrets, and `LogEventRedactor` scrubs exceptions down to type names, `Type.Method` frames (no file/line), SQLSTATE, and HTTP status without passing the exception instance to sinks. Credential properties are masked unconditionally (`IsCredentialName`); personal-data properties are masked when `maskPersonalData: true` (`IsPersonalDataName`), with bounded depth, collection size, and string length. Diagnostics log route templates (never raw paths), `SafeTraceId` accepts caller request IDs only against a strict pattern, and `SafeSpanProcessor` strips SQL text, parameters, and exception messages/stacks from spans.
- **Public errors**: `PublicError` never exposes exception messages, types, or stack traces.
- **Service-to-service verification**: `SignedServiceAssertion.Verify` returns `null` on any mismatch (`RS256` only, exact `POST`, path, body digest, issuer/audience/type, expiry, known active RSA key within allowed key-size bounds); consumers enforce replay protection via `ReplayId`. `EntitlementTransportOptions` requires HTTPS origins (loopback HTTP and local PEM signing allowed only in local development without Key Vault), rejects retired or cross-purpose reused keys, and fails closed on malformed keys. `PrivateIntegrationRequest.ReadAsync` enforces `Cache-Control: no-store`, exact path, JSON content type, a single `Authorization: Bearer` header, and non-empty bounded bodies.

## Testing

Verified via `SafeDiagnosticsConsumerRegressionTests` and `SharedSecurityConsumerRegressionTests` in `tests/backend/shared/` ([README](../README.md)).
