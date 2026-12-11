# Merchant Backend Patterns

Merchant-specific implementation patterns. Repository-wide code and layering rules live in [`AGENTS.md`](../../../../AGENTS.md) and [`.agents/rules/maintainability.md`](../../../../.agents/rules/maintainability.md); system invariants and lock orders live in [architecture.md](architecture.md).

## Features, errors, and signed receivers

- Features live under `Intelibill.Application/Features/<Feature>/` (`Commands/`, `Queries/`, `Services/`), with `AddScoped` collaborators sharing the request's `IUnitOfWork` and `ErrorOr<T>` Wolverine handlers.
- Controllers return `.ToActionResult(...)` or `.ToProblemResult()` over `Intelibill.Application/Common/Errors/` (`Errors.<Area>.cs`) and never switch on error types.
- **Signed receivers (`Intelibill.Api/Internal/`) exception**: actions map receiver outcomes to contract-pinned bare `IResult` status codes (`SignedWriteAnswers`), carry `[AllowAnonymous]`, `[DisableRateLimit]`, and `[LicenceAction(LicenceAction.InternalService)]`, take **zero bound action parameters** (any bound parameter causes MVC to read a form body before raw-body signature verification), and inject only the receivers used by that controller's actions (split controllers otherwise).

## Persistence and projections

- Handlers mutate domain aggregates through repositories (`RepositoryBase<TEntity>`) and `IUnitOfWork`, recognizing write/concurrency errors only via `when (unitOfWork.IsConcurrencyConflict(ex))` or `when (unitOfWork.IsWriteFailure(ex) && ...)` filters (letting transient DB errors escape to the transaction owner).
- Domain events collected during `SaveAndPublishAsync` publish *after* commit for secondary side effects only — never for work that must commit atomically with the write.
- Row-lock query tags (`.ForUpdate()`, `.ForNoKeyUpdate()`, `.ForShare()`, `.ForUpdateSkipLocked()`) and `StatementWriteContext` single-row SQL-only inserts follow [shared PostgreSQL persistence](../../shared/architecture_doc/architecture.md#postgresql-persistence). Unchanged-value updates that advance `xmin` to fence stale writers remain writes, not `SELECT` locks. Any `ExcludeFromMigrations()` persistence record for an existing SQL-only table must be classified in both the audit and tenant manifests (using `SignedServiceData` for signed licensing/billing tables).
- **Append-only GST projections**: outward `gst_outward_lines` rows are built by pure domain projectors inside `Sale` / `SaleReturn` methods and saved via the aggregate's private collection; inward `gst_inward_lines` rows are built by `GstInwardLineProjector` and staged through the insert-only repository inside the ambient financial-operation transaction.

## Posting handlers, configuration, streaming, and exports

- **Posting handlers**: keep transaction scope, `try`/`catch`/`finally`, and every lock/fence visible in the top-level `Handle` method in the lock order defined in [architecture.md](architecture.md#rules-for-every-workflow) (`RecordSaleCommandHandler` is the reference).
- **Configuration**: bind settings to `*Options` classes with `const string SectionName`, validation attributes/validators, and `ValidateOnStart()`.
- **Large reads & raw JSON uploads**: unbounded reads stream `IAsyncEnumerable<T>` directly to HTTP with `CancellationToken` (`GET /api/items/stream`); bounded reads use keyset/paged limits. Raw GSTR-2B uploads pass `JsonElement.GetRawText()` from a size-bounded envelope, validate the entire statement before writing, and keep raw upload bodies out of public projections and operation-replay payloads.
- **Accounting exports**: project posted facts into `AccountingVoucher` (positive bill-allocation amounts summing to their ledger line; Tally writers apply debit/credit signs) and hash the serialized voucher *before* assigning the import action so retries on unchanged ranges stay idempotent.

## Integration tests

Each test runs against its own PostgreSQL database in parallel within and across classes. Every test class must:
- connect only through its own `ApiWebApplicationFactory` or `fixture.AcquireDatabaseAsync()`;
- assign unique names to cluster-wide PostgreSQL objects (databases, roles);
- filter `pg_stat_activity` queries by `current_database()` or a known backend `pid`;
- join `[Collection(SerialIntegrationTestGroup.Name)]` when observing process-wide state or asserting short wall-clock windows;
- enable `productionLockBudgets: true` only when testing lock-timeout failure against a held lock.
