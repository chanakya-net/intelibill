# Shared Backend Libraries — Architecture

Scope: `src/backend/shared/`. Commands and Dockerfile rules: [README](../README.md). Consumers: [merchant backend](../../intelibill/architecture_doc/architecture.md) and [licensing service](../../licensing/architecture_doc/architecture.md).

## Dependency boundaries

- `Intelibill.Shared.Contracts` takes zero project or NuGet references; `Intelibill.Shared.Security` references only `Contracts` and `BCrypt.Net-Next` (neither references ASP.NET Core or EF Core).
- `Intelibill.Shared.Web` references no `Intelibill.*` project at all (not even `Contracts` or `Security`).
- Neither consumer's `Domain` layer references any shared library, and no shared project references a merchant or licensing assembly (`BuildBoundaryTests`).
- `OpaqueTokenPrimitives` and `BcryptPasswordHashing` must remain format-compatible with existing stored hashes in both databases; records carrying credentials or PII override `ToString()`.

## Web host and persistence traps (`Intelibill.Shared.Web`)

### PostgreSQL persistence

- **Singleton `RowLockCommandInterceptor.Instance` & ordering**: query-compilation interceptors are EF singletons — always register `RowLockCommandInterceptor.Instance` (never `new` per `DbContext`, which defeats EF's internal service-provider cache) and place it **before** any `set_config`-prefixing interceptor so lock tags appearing after prepended SQL or outside an explicit transaction fail immediately.
- **Entity reload discard**: `LockSingleOrDefaultAsync` and `LockListAsync` reload previously tracked entities after locking, deliberately discarding unsaved local edits and refreshing `xmin`.
- **Statement-local SQL-only inserts (`StatementWriteContext`)**: inserts a single `ExcludeFromMigrations` record on the owner's open connection and transaction without flushing pending domain entities or firing staged `SaveChanges` audits. Never widen `INSERT`-only runtime DB grants to satisfy `RETURNING` — supply matching constant defaults with `ValueGeneratedNever` or keep a justified raw insert.
- **Explicit transaction requirement**: `PostgresSessionSettings` (`set_config(..., true)`), `PostgresAdvisoryLocks`, `DatabaseTransactionModes`, and `EnterLockBudgetAsync` (caller owns savepoints/rollbacks) all require an open transaction so pooled connections never leak session state.

### Wolverine registration

`AddInteliBillWolverine(applicationAssembly, configureHost)` requires `applicationAssembly` explicitly because Wolverine otherwise infers and caches the first caller's assembly process-wide across in-process test hosts. Outside `Development`, it sets `TypeLoadMode.Static` (refusing startup without pre-generated handlers) and suppresses Wolverine's unredacted failure logs and exception span events.

## Required consumer host wiring

Every consuming API host must:
1. Register `AddSafeErrorHandling()` and `UseMiddleware<ExceptionHandlingMiddleware>()` (`499` on pre-start disconnect; connection abort + `SafeDiagnosticWriter` after response start; `SafeErrorFactory` otherwise).
2. Route all Serilog sinks (host and DI `ILogEventSink`) through `WriteToRedactedSinks` with `LogEventRedactor`.
3. Add `SafeSpanProcessor` to OpenTelemetry tracing before any exporter.
4. Register `AddDatabaseLockTimeouts`, `BcryptPasswordHashing`, and `OpaqueTokenPrimitives` as singletons.
5. Read every internal service-to-service `POST` via `PrivateIntegrationRequest.ReadAsync`.

## Security invariants

- `LogEventRedactor` and `SafeSpanProcessor` strip exception messages/instances, source lines, SQL text/parameters, credentials, and (when `maskPersonalData: true`) personal fields; diagnostics log route templates only, and `PublicError` never exposes exception text or stack traces.
- `SignedServiceAssertion.Verify` and `EntitlementTransportOptions` fail closed on any purpose, method, path, digest, clock, key-size, or retired/cross-purpose key mismatch (loopback HTTP and local PEM signing are refused when Key Vault or non-dev origins are active).
