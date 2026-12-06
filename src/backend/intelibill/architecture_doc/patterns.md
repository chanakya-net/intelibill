# Merchant Backend Patterns

How code in the merchant API is written. Repository-wide rules are in [`AGENTS.md`](../../../../AGENTS.md) and
[`.agents/rules/maintainability.md`](../../../../.agents/rules/maintainability.md); design and invariants are in
[architecture.md](architecture.md). Before adding code, copy the nearest existing feature.

## Features and registration

- A feature lives in `Intelibill.Application/Features/<Feature>/`, split into `Commands/`, `Queries/` and
  `Services/`.
- Each layer registers its own services in its `DependencyInjection.cs`. Application collaborators are registered
  `AddScoped`, so they share the request's unit of work.
- Wolverine discovers handlers in the Application assembly. A handler's `Handle`/`HandleAsync` takes the message
  first and returns `ErrorOr<T>`. A message with a registered `IValidator<T>` is validated before the handler runs.

## Errors

- Errors live in `Intelibill.Application/Common/Errors/`, one `partial class Errors` file per area
  (`Errors.Customer.cs`).
- Controllers return `.ToActionResult(…)` or `.ToProblemResult()` and never switch on error types.

## Persistence

- Domain defines repository interfaces; Infrastructure implements them on `RepositoryBase<TEntity>`.
- Handlers write through `IUnitOfWork`, never `DbContext` directly.
- Application recognizes persistence failures only through the unit of work, in an exception filter:
  `when (unitOfWork.IsConcurrencyConflict(ex))`, or `when (unitOfWork.IsWriteFailure(ex) && …)` with the unit-of-work
  test first. A transient database failure escapes to the transaction owner.
- One `IEntityTypeConfiguration<T>` per entity in `Infrastructure/Data/Configurations/`.
- `ApplicationDbContext` sets `UpdatedAt` on save. Domain events are published after the save, outside the
  transaction: use them for secondary work only, never for anything that must commit with the write.

## Projection rows through the aggregate

When an append-only relational projection must commit atomically with a frozen document (such as `gst_outward_lines`
for `Sale` invoices, and later credit notes on `SaleReturn` or inward lines on `SupplierBill`), do **not** add a writer
service dependency to posting handlers. Instead, project the rows through a pure domain projector
(`GstOutwardProjection`) inside the aggregate's attach method (`Sale.AttachInvoiceDocument(document, returnPeriod)`)
and persist them via an EF-mapped private collection on the aggregate. This keeps posting handlers within dependency
limits, guarantees atomicity in the single `SaveChangesAsync`, and makes a document without ledger rows unrepresentable
through the domain.

## Posting handlers

A handler that posts money or stock reads as an ordered list of named steps. The top-level method keeps the
transaction, its `try`/`catch`/`finally` and every lock or fence, in the lock order of
[architecture.md](architecture.md#rules-for-every-workflow). Work that needs its own repositories goes to
a collaborator next to the handler. `RecordSaleCommandHandler` is the reference.

## Configuration

A new setting binds to an `*Options` class with a `const string SectionName`, validated with
`ValidateDataAnnotations()` (or a validator) and `ValidateOnStart()`, so a bad setting stops startup.

## Large reads

An unbounded result streams as `IAsyncEnumerable<T>` written straight to the response (`GET /api/items/stream`),
never buffered into a list, with the cancellation token passed through. Everything else pages with a bounded size.

## Integration tests

Each test gets its own database, and tests run in parallel within and across classes. A new test class must:

- reach the database only through its own `ApiWebApplicationFactory` or `fixture.AcquireDatabaseAsync()`;
- give cluster-wide objects (databases, roles) a unique name;
- filter `pg_stat_activity` on `current_database()` or a known pid;
- join `[Collection(SerialIntegrationTestGroup.Name)]` if it observes process-wide state or asserts short
  wall-clock windows;
- ask for `productionLockBudgets: true` only when a single request must give up on a held lock.
