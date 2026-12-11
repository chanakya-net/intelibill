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
- The signed licensing receivers in `Intelibill.Api/Internal/` are the exception: their answers are status codes the
  licensing contract pins, so they map a receiver's result to bare `IResult` statuses themselves (`SignedWriteAnswers`
  for write commands). A new receiver copies one of them, keeps `[AllowAnonymous]`, `[DisableRateLimit]` and one
  `[LicenceAction(LicenceAction.InternalService)]`, and verifies the raw body before reading any typed input. Its
  services come through the constructor and its actions take no parameters: any bound parameter makes MVC read a
  form body before the action. A controller resolves only the receivers its actions use; split it otherwise.

## Persistence

- Domain defines repository interfaces; Infrastructure implements them on `RepositoryBase<TEntity>`.
- Handlers write through `IUnitOfWork`, never `DbContext` directly.
- Application recognizes persistence failures only through the unit of work, in an exception filter:
  `when (unitOfWork.IsConcurrencyConflict(ex))`, or `when (unitOfWork.IsWriteFailure(ex) && …)` with the unit-of-work
  test first. A transient database failure escapes to the transaction owner.
- One `IEntityTypeConfiguration<T>` per entity in `Infrastructure/Data/Configurations/`.
- `ApplicationDbContext` sets `UpdatedAt` on save. Domain events are published after the save, outside the
  transaction: use them for secondary work only, never for anything that must commit with the write.

### PostgreSQL lock queries

Use `.ForUpdate()`, `.ForNoKeyUpdate()`, `.ForShare()` or `.ForUpdateSkipLocked()` on simple mapped-table
queries, in the existing operation's explicit transaction. The context registers `RowLockCommandInterceptor`;
the host orders it before tenant-context SQL injection. Keep existing tracked-row reloads and acquisition order.
Do not compose includes onto these tags: they apply to the final SELECT and would widen a subquery-only lock.
Unchanged-value updates that fence stale `xmin` writers remain writes, not read locks.

## Append-only projections

For outward GST documents, attach projection rows through the aggregate. The pure domain projector builds
`gst_outward_lines` inside `Sale.AttachInvoiceDocument` or the related `SaleReturn` methods. EF saves the
aggregate's mapped private collection in the same transaction.

Inward originals and reversals share an insert-only repository. The pure `GstInwardLineProjector` builds facts
from a frozen supplier bill or expense GST detail. The posting collaborator stages these facts with the bill or
expense and its related writes. The operation owner saves in the ambient financial operation transaction.
Supplier return acceptance stages all groups and the commercial credit in that same transaction.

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

## Accounting exports

Project posted evidence to `AccountingVoucher` before formatting. Use the source ID and a deterministic suffix
for derived postings. Bill allocations carry positive amounts in the model and must total their ledger line.
The Tally writer applies the debit or credit sign to both. Item vouchers use the same financial entries with
lot allocations, and stock-only journals carry their validated physical entries. The tracking hash measures the
serialized voucher before its import action is assigned so retrying an unchanged range does not create a change.

## Integration tests

Each test gets its own database, and tests run in parallel within and across classes. A new test class must:

- reach the database only through its own `ApiWebApplicationFactory` or `fixture.AcquireDatabaseAsync()`;
- give cluster-wide objects (databases, roles) a unique name;
- filter `pg_stat_activity` on `current_database()` or a known pid;
- join `[Collection(SerialIntegrationTestGroup.Name)]` if it observes process-wide state or asserts short
  wall-clock windows;
- ask for `productionLockBudgets: true` only when a single request must give up on a held lock.

## Bounded raw JSON uploads

The GSTR-2B command receives the exact `JsonElement.GetRawText()` from a bounded upload envelope.
It validates the entire supported statement before any write. Use a digest of the original UTF-8 text
for version comparison and hash the period, registration and digest for financial-operation recovery.
The archive keeps original text. Public reads project import metadata and computed figures so neither
operation replay nor ordinary report logging carries the upload body.


### Mapping an existing SQL-only table

Use an infrastructure persistence record with explicit column names, store types, nullability and its
existing key. Mark its table `ExcludeFromMigrations()`; do not recreate or simplify its PostgreSQL
constraints. Update the model snapshot without a migration and run the catalogue-parity test to prove
there is neither DDL nor a pending model change. Classify the entity in both audit and tenant manifests.
Signed licensing and billing channels keep their operation-specific forced-RLS policies and grants;
map their classification as `SignedServiceData` rather than exempting them from tenant protection.

Apply filters, ordering and pagination before projecting positional DTO constructors. When a projection
must remain composable, use property member bindings or a terminal expression projection so EF can bind
subsequent predicates server-side. Preserve nullable scalar projections: a missing row must not become
`Guid.Empty` or `0` when the original read returned `null`.

For SQL-only record inserts, keep `Add` and `SaveChangesAsync` visible in the operation using its
`CreateStatementWriteAsync` scope. Never save through the owner context merely to replace raw SQL: that would
flush unrelated pending entities and audits. Do not introduce a savepoint or read generated defaults when the
original single statement did neither. Row-initializer partials only map data and never save or lock.
