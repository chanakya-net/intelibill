# Shared Backend Libraries — Architecture

Scope: `src/backend/shared/` only. The consumers are described in their own documents:
[merchant backend](../../intelibill/architecture_doc/architecture.md) and
[licensing service](../../licensing/architecture_doc/architecture.md).

## Dependency rules

```
Intelibill.Shared.Contracts   (no project references, no packages)
        ^
Intelibill.Shared.Security    (Contracts + BCrypt.Net-Next only)

Intelibill.Shared.Web         (no project references; ASP.NET Core, EF Core, FluentValidation,
                               Serilog, OpenTelemetry, Wolverine)
```

- No shared project references a merchant or licensing project. `Shared.Web` references no
  `Intelibill.*` assembly at all, including the other two shared libraries.
- `Contracts` and `Security` stay framework-neutral: no reference to `Microsoft.AspNetCore*` or
  `Microsoft.EntityFrameworkCore*` assemblies.
- Neither consumer's Domain project references a shared library.
- These rules are enforced by tests, not convention (see [Testing](#testing)).

## Intelibill.Shared.Contracts

Namespace `Intelibill.Shared.Contracts.V1`, one file per integration area. Each area typically has a
static `*V1` class with what both sides must agree on (internal paths, body limits, action names,
schema versions, pure validation helpers) and sealed `record` DTOs suffixed `V1`, some with `IsValid()`
self-checks.

- The entitlement transport uses the strict serializer `EntitlementSnapshotsV1.Json` on both sides.
- Records that carry credentials or personal details override `ToString()` so the default record
  rendering cannot leak them.
- **Shop registration** (`ShopRegistrationV1`) carries only the shop's name, city, reference and
  revision, plus transport identities.
- **Plan switches** carry an optional `CheckoutPlanSwitchV1` in the checkout snapshot. Its two gross prices, credit and prior paid interval
  enter the snapshot hash only for a switch. The order amount is the new gross price less the frozen credit.
  The source package and any funded capacity increases must match the target offer’s development-fixture status.

- **Billing lookups** (`BillingLookupsV1`) put the parent account in the signed path and the session
  and query in the signed body.
- **Billing change stamps** (`BillingChangeStampsV1`) are opaque equality tokens: clients reload their
  data on the first response and whenever the token changes.
- `BusinessReferences` generates and validates the readable `PREFIX-XXXX-XXXX` references.

## Intelibill.Shared.Security

| Type | Responsibility |
|---|---|
| `IPasswordHashing` / `BcryptPasswordHashing` | BCrypt hash and verify. |
| `OpaqueTokenPrimitives` | Create an opaque token and the hash that is stored in its place. |
| `SignedServiceAssertion` | Sign and verify the RS256 assertion on service-to-service calls. Purposes: `LicensingDelivery` (licensing to merchant), `MerchantEvents` and `ShopRegistrations` (merchant to licensing). |
| `EntitlementTransportOptions` | Configuration section `EntitlementDelivery`: peer origin, local key, public and retired keys. |

## Intelibill.Shared.Web

| Folder | Responsibility |
|---|---|
| `Logging/` | `LogEventRedactor` rewrites every Serilog event before any sink sees it; `SafeDiagnosticWriter` records a request failure from allowlisted facts only. |
| `PublicErrors/` | `SafeErrorFactory` maps an exception to the public error; `SafeTraceId` resolves a log-safe trace id. |
| `Middleware/` | `ExceptionHandlingMiddleware` catches unhandled exceptions and answers with the problem envelope. |
| `Observability/` | `SafeSpanProcessor` strips SQL text and exception details from spans before export. |
| `Http/` | `PrivateIntegrationRequest` strictly reads internal service-to-service POSTs. |
| `Persistence/` | PostgreSQL row-lock query tags/interceptor, transaction-local settings, advisory locks and `lock_timeout` budgets; EF write-failure classification. |
| `Delivery/` | `LeasedHttpOutbox` and its worker deliver entitlement messages between the services. |
| `Messaging/` | `AddInteliBillWolverine` registers Wolverine the same way in both API hosts. |

### Error path

`ExceptionHandlingMiddleware` handles three cases:

1. Caller disconnected: status 499 if the response has not started; no diagnostic, no body.
2. Response already started: the diagnostic is written and the connection is aborted, so a partial
   body is never followed by a problem document.
3. Otherwise: `application/problem+json` with `{type,title,status,code,traceId,errors?}`.

`SafeErrorFactory` mapping (the only codes this library emits):

| Exception | Status | Code |
|---|---|---|
| FluentValidation `ValidationException` | 400 | `Validation.Failed` (with field errors) |
| `BadHttpRequestException` | its own status | `Request.Invalid` |
| `ArgumentException` | 400 | `Request.Invalid` |
| Stale-row `DbUpdateConcurrencyException` | 409 | `Concurrency.Conflict` |
| `UnauthorizedAccessException` | 401 | `Auth.Unauthorized` |
| anything else | 500 | `Internal.Unexpected` |

Status 500 and above is logged as an error, everything else as a warning.

### Delivery

The consumer supplies a `LeasedHttpOutbox` over its own `DbContext` and an `ILeasedHttpDestination`;
`LeasedHttpDeliveryPump.Register` adds the background worker and the named `HttpClient`. No database
transaction spans the HTTP call: a message is claimed with a lease, sent, then finished. The outbox
tables and SQL functions are owned by each consumer's migrations.

### PostgreSQL persistence

The provider-neutral relational dependency supplies PostgreSQL-only helpers without an Npgsql dependency:

- `RowLockQueryableExtensions` uses fixed `TagWith` markers. A consumer must explicitly register the stateless
  `RowLockCommandInterceptor`; it appends the corresponding fixed lock clause to the final SELECT after EF's
  projection and LIMIT, retaining mapped `xmin` concurrency columns. Both synchronous and asynchronous command
  paths refuse tagged commands without an explicit transaction, conflicting modes and non-SELECT commands.
  Re-interception does not append a second clause. Untagged commands are unchanged.
- Use base-table entity or key queries only, not includes/split queries, aggregates, DISTINCT, grouping or set
  operations. PostgreSQL locks all selected tables, so joining unrelated tables would obscure lock order.
  Keep lock acquisitions in operation methods and preserve their order. The library owns no transaction or save.
- `LockSingleOrDefaultAsync` and `LockListAsync` materialise the tagged query with tracking in the supplied owning
  context, then reload only instances tracked before the lock. This deliberately replaces stale unsaved values
  and their concurrency tokens; newly tracked instances need no second read.
- `EnterLockBudgetAsync` reads the exact previous timeout and returns an idempotent async-disposable scope.
  Nested budgets restore their caller's value. Disposal is uncancelled and never writes into a replacement
  transaction. SQLSTATE `25P02` during restoration is suppressed because only the caller's rollback can recover
  an aborted transaction; other restoration failures are not hidden. Savepoint creation/recovery stays with callers.
- `PostgresSessionSettings` requires an explicit transaction and sends parameterized names and values to
  `set_config(..., true)`. Batches unnest two parameter arrays in one round trip; settings must be independent
  of assignment order. No session-persistent configuration is left on pooled connections.
- `PostgresAdvisoryLocks` requires an explicit transaction and parameterizes either a bigint key or a text key
  hashed by PostgreSQL `hashtextextended(key, 0)`. Transaction completion releases the locks.

Each SQL primitive carries a `// Raw SQL reason:` comment because EF cannot express these PostgreSQL operations.
The existing `SetLockTimeoutAsync` remains available for callers that manage their own save/restore boundaries.
Both consuming contexts register the row-lock interceptor. Merchant registration runs it before the tenant
context command interceptor, so an autocommit lock query cannot hide behind the context-setting prefix.
`ForNoKeyUpdate()` preserves the weaker lock used when foreign-key-only inserts must not queue.

### Messaging

`AddInteliBillWolverine(applicationAssembly, configureHost)` holds the Wolverine settings both hosts share:
manual extension discovery, `ServiceLocationPolicy.AllowedButWarn`, runtime compilation, FluentValidation
middleware for explicitly registered validators, and, outside Development, handlers loaded only from pre-generated code
(`TypeLoadMode.Static`, startup fails if one is missing). It turns off Wolverine's detailed handler failure log and
exception span events: these can print message members and exception text. Inline invocation failures reach the
host's safe error middleware. Queued handlers can still emit redacted error-queue summaries (message type and id). It adds no transport, message
store, retry policy or transactional middleware. `applicationAssembly` is the API assembly that `codegen write` compiles the generated
handlers into; it is named, not inferred, because Wolverine otherwise takes it from the caller's stack and keeps
the first answer for the whole process. Handler discovery and host middleware go in `configureHost`.
`WolverineFx.RuntimeCompilation` is a compile-time reference here, so each API host references it itself.

## Consumer wiring

Each host that uses these libraries must:

- register `AddSafeErrorHandling()` and `UseMiddleware<ExceptionHandlingMiddleware>()`;
- send every log sink through `WriteToRedactedSinks` with a `LogEventRedactor`;
- add `SafeSpanProcessor` to its tracing pipeline;
- register `AddDatabaseLockTimeouts`, `BcryptPasswordHashing` and `OpaqueTokenPrimitives` as singletons;
- read every internal integration POST through `PrivateIntegrationRequest.ReadAsync`.

## Security invariants

Logging and diagnostics:

- `LogEventRedactor` is a backstop, not the boundary: callers must still not log secrets. It
  replaces the event's exception with type names and frames, masks credential-named properties at
  every depth, scrubs `name=value` secrets, `Bearer`/`Basic` credentials and exception `ToString()`
  text from strings and templates, and bounds depth, element count and string length.
- Credential masking is unconditional. Personal data is masked only when the host passes
  `maskPersonalData: true`. `LogEventRedactor.IsCredentialName` and
  `LogEventRedactor.IsPersonalDataName` expose the same normalized exact-name and suffix rules so
  other pipelines (such as audit event writers and manifest guards) stay aligned with log redaction.
- `WriteToRedactedSinks` puts both the host's exporters and any container-registered
  `ILogEventSink` behind the redactor; nothing is written beside them.
- An exception's message, `Data` or provider payload is never read: only type names, `Type.Method`
  frames without file or line, a SQLSTATE and an HTTP status. The exception object never reaches the
  logger.
- Diagnostics record the route template, never the raw path.
- `SafeTraceId` uses a caller-supplied request id only if it matches a strict pattern, so a caller
  cannot inject text into a log line.
- `SafeSpanProcessor` removes exception messages, stack traces, SQL text and bound parameters from
  spans before export, and keeps the error status.

Public errors:

- `PublicError` never carries exception text, type or stack. Validation messages are the one
  exception, and a field message that echoes the attempted value is replaced by a generic message.

Service-to-service transport:

- `SignedServiceAssertion.Verify` returns `null` for anything unexpected: a malformed or oversized
  token, an algorithm other than `RS256`, the wrong type, issuer or audience, a method other than
  `POST`, a path or body digest mismatch, an expired assertion, an unknown key or an out-of-range RSA
  key size. Replay protection is the consumer's job, using the returned `ReplayId`.
- `EntitlementTransportOptions` accepts only an HTTPS peer origin (loopback HTTP only in local
  development). Retired keys never verify. A key reused for another purpose, or as the local private
  key, is rejected. Local PEM signing is allowed only in local development with no Key Vault key
  configured. A malformed key disables the trust path instead of throwing.
- `PrivateIntegrationRequest.ReadAsync` sets `Cache-Control: no-store` and rejects the request
  unless the path matches exactly, the content type is JSON, exactly one `Authorization: Bearer`
  header is present, and the body is non-empty and within the limit.

Credentials and locks:

- The opaque-token hash format and the BCrypt format must stay compatible with values already stored
  by either service.
- `SetLockTimeoutAsync` sets `lock_timeout` for the current transaction only. New scoped budgets, local-session
  configuration and advisory-lock helpers require an explicit transaction; row-lock tags require the interceptor
  and an explicit transaction at execution.

## Testing

Consumer test factories may compile handlers when no generated-code run was requested. Both merchant and
licensing factories apply that test-only setting; deployed hosts still require generated handlers outside
Development, and the source-only process probe checks that refusal independently.

Compatibility is tested through the consumers, in `tests/backend/shared/`. Both projects start the
real merchant and licensing hosts:

- `SafeDiagnosticsConsumerRegressionTests` (`Shared.Web`): identical safe problem documents from both
  APIs, no exception text or secrets in sinks or spans, PII and credential masking, `LogEventRedactor`
  name classification unit tests, and the `Shared.Web` reference rule. Persistence tests use isolated PostgreSQL
  Testcontainers to cover row locks, mapped `xmin`, stale tracker refresh, transaction-local settings, advisory
  locks, nested timeout scopes and restoration after failed transactions.
- `SharedSecurityConsumerRegressionTests` (`Shared.Security`, `Contracts`): password and token
  compatibility, the `OpaqueTokenV1` wire shape, authority isolation between the two services, and
  `BuildBoundaryTests`, which asserts the dependency rules above and that the merchant Dockerfiles copy
  the `Security` and `Contracts` project files before `dotnet restore`.

How to run them is in the [README](../README.md).


### Native scalar projections

`SingleValueQuery` creates a query expression, not a connection, transaction or SQL command. Its immutable
expression supplies exactly one inline value, explicitly ordered by that value, and composes the caller's
projection directly into EF's expression tree. This permits native `HasDbFunction` scalar calls without
reading an application table merely to supply a query root. No delegate is compiled or invoked client-side.
The calling context retains control of execution, cancellation and any existing transaction.

### Statement-local inserts

`StatementWriteContext` shares the owner's existing provider connection, model, transaction ID and command
interceptors. It owns neither connection nor transaction. Stores explicitly add and save only their statement
rows, so a replacement for a raw insert cannot flush pending domain entities or trigger the owner's staged
SaveChanges audits. Implicit transactions and automatic savepoints are disabled on this secondary context:
the operation's existing savepoints and provider-error handling remain authoritative. Provider `DbException`
instances are rethrown without wrapping so existing SQLSTATE classifications and retry boundaries stay intact.
The context refuses a missing transaction and cancellation before acquiring resources. INSERT-only grants
must not be widened to permit EF-generated `RETURNING`; supply existing constant defaults explicitly or keep
an individually documented raw insert when a generated value cannot be read at that point.


### Native JSON and transaction modes

`PostgresJsonFunctions` registers existing PostgreSQL built-ins, not schema objects. Its SQL-expression translation
casts the JSON argument to JSONB explicitly, including captured parameters that EF initially maps as text. Path
extraction and scalar casts execute on the server. Zero-path text extraction is a JSONB-to-text cast; a JSON null
is preserved by JSON extraction while text extraction returns SQL NULL. No serializer or client predicate replaces
PostgreSQL's null, formatting or cast-error semantics.

`SetReadOnlyAsync` and `CheckDeferredConstraintsAsync` execute only in an existing transaction. They do not create
or recover savepoints. A timestamp-valued local session setting preserves the server's timestamp-to-text conversion.
Native void functions are projected as `function(...) IS NULL` over the single inline row: their result is never
materialized as CLR text, and the function call must not be pruned by replacing its projection with a constant.

Row-lock validation walks the outer EF query-source chain before translation. Only supported single-base-table
queries may carry lock tags; existence/aggregate terminals, joins, includes, grouping, distinct/set operations
and nested tag scopes fail before a command is sent. Command validation refuses reserved line-comment tags
that occur after SQL, accounting for PostgreSQL quoted strings, identifiers, dollar-quoted bodies and nested
block comments. This makes interceptor misordering an error, not an unlocked query.

Register the stateless `RowLockCommandInterceptor.Instance` consistently: query-compilation interceptors are
EF singleton services, so creating a new instance for each context defeats EF's internal provider cache.
