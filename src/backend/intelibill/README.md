# Merchant Backend (`Intelibill.Api`)

The merchant API: multi-shop inventory, billing, purchasing, credit, tills and offline-sale reconciliation for
shop owners and their staff. It serves the merchant web app ([`src/frontend/intelibill`](../../frontend/intelibill/README.md))
and the Android app.

Design, invariants and functional areas: [architecture_doc/architecture.md](architecture_doc/architecture.md).
Implementation patterns: [architecture_doc/patterns.md](architecture_doc/patterns.md).

The subscription checkout endpoints relay licensing quotes. A paid plan or billing-cycle switch shows the new package price,
the credit for the current paid period and the amount due.

The TallyPrime profile is available at `GET/PUT /api/shops/{shopId}/tally-profile`. Owners update the
profile and replace ledger mappings at `PUT /api/shops/{shopId}/tally-profile/ledger-mappings`.
Owners and Managers can export masters, vouchers or both at `GET /api/exports/tally`, track a full or
only-new export at `POST /api/exports/tally/batches`, list batches at `GET /api/exports/tally/batches`,
re-download one at `GET /api/exports/tally/batches/{id}/file`, and download opening balances at
`POST /api/exports/tally/opening-balances?asOf=yyyy-MM-dd` (a POST because it records a batch). For both, the ZIP contains `1-masters.xml`
and `2-vouchers.xml`. The sales endpoint now supports Excel and PDF. Background export jobs live at `POST /api/exports/jobs`,
`GET /api/exports/jobs`, `GET /api/exports/jobs/{id}` and `GET /api/exports/jobs/{id}/file` (Owner/Manager,
`History`), pushing `ExportJobCompleted` notices on `/hubs/shop-updates` when a job finishes or fails. See the
[TallyPrime test guide](../../frontend/intelibill/tests/tally-export-manual.md) for local verification.
Shop GST filing profiles live at `GET/PUT /api/shops/{shopId}/gst-filing-profile` (Owner declares revisions,
Owner/Manager reads).
GST outward ledger diagnostics live at `GET /api/gst/outward-ledger/gaps?from=yyyy-MM&to=yyyy-MM` (Owner/Manager,
`History`) and `POST /api/gst/outward-ledger/backfill` (Owner only, `OperationalCapacity`; idempotent — projects up to
1,000 documented GST-registered sales per call that do not yet have `gst_outward_lines` rows).
Statutory GST credit notes issued from Regular-seller sale returns are read at
`GET /api/sales/returns/{saleReturnId}/credit-note` (`History`); each shop configures its separate
`creditNoteSeriesCode` (default `CN`) through `PUT /api/shops/{shopId}/tax-profile` (and `POST /api/shops`).
GST return periods live at `GET /api/gst-returns/periods?fiscalYear=YYYY` and
`GET /api/gst-returns/{returnType}/{period}` (Owner/Manager, `History`), with GSTR-1 / IFF report summary and exports
at `GET /api/gst-returns/{returnType}/{period}/gstr1` and
`GET /api/gst-returns/{returnType}/{period}/gstr1/export?format=json|xlsx` (returning `X-Gst-Figures-Hash`), and
Owner-only idempotent transitions at `POST /api/gst-returns/{returnType}/{period}/prepare` and
`POST /api/gst-returns/{returnType}/{period}/file` (`SourceCorrection`); `POST /api/posting-periods/{period}/reopen`
accepts `acknowledgeFiledReturn` when reopening a month covered by a filed return.

Supplier create and update at `POST /api/suppliers` and `PUT /api/suppliers/{id}` take `registrationType`,
`gstin`, `stateCode`, `pan` and `legalName`. The directory searches GSTIN prefixes. Customer create and update at
`POST /api/customers` and `PUT /api/customers/{id}` accept an optional `registrationType`. Customer reads return the
stored selection and `effectiveRegistrationType`. For `Uin` registration, use the `uin` field on writes and reads.

### Supplier bills and purchase returns

Owners can view `GET /api/shops/current/purchase-basis` and enable `PUT /api/shops/current/supplier-payable-basis`
or `PUT /api/shops/current/inventory-cost-basis`. Both writes use an operation key. The inventory cost switch takes
an effective date of today or later. Supplier balances return open bill and legacy receipt targets, unallocated
credit and unbilled receipt value. Payment allocations use `targetType: SupplierBill` for bill targets.

- Use `POST /api/supplier-bills/preview` to calculate taxes and the document total and check `totalMatchesEntered`.
  Submit the same data with an `operationKey` to `POST /api/supplier-bills`. Both take the supplier, document
  type, printed number and date, optional booking date and place of supply, reverse-charge flag, round-off,
  printed total and GST lines. Each line specifies HSN/SAC, UQC, quantity, supply class, taxable value, GST and
  cess rates, ITC treatment and optional receipt lot and printed-tax override. A reverse-charge document can
  carry an external self-invoice number and date. The request may link a supplier debit or credit note to its
  original invoice. Preview and detail show `itcTimeBarred` when an otherwise eligible invoice or debit note is
  booked after the ordinary following 30 November date so users can review the applicable ITC deadline.
- `GET /api/supplier-bills` filters by supplier, status, booking-date range and document type. Follow
  `nextCursor` with the same filters. Detail is at `GET /api/supplier-bills/{id}`. The picker at
  `GET /api/supplier-bills/unbilled-lots?supplierId={id}` can also filter by `purchaseOrderId` or
  `purchaseOrderReceiptId`. The `unbilled-lots/page` route adds a cursor and an exact `receiptValueIds` filter.
  Purchase order and receipt detail expose `supplierBillId` on linked lots.
- Owners void bills through `POST /api/supplier-bills/{id}/void` with a reason and `operationKey`. Recover a
  recorded operation through `GET /api/financial-operations/{operationType}/{operationKey}` using
  `supplier-bill-record` or `supplier-bill-void`.
- `GET /api/supplier-returns/{id}/debit-note` reads the frozen purchase debit note issued when goods ship back.
  Credit acceptance at `POST /api/supplier-returns/{id}/credit` takes `creditNotes` with one supplier credit
  note per original bill. Each includes `originalBillId`, supplier document number/date, and every returned
  line in the group with its taxable value and optional GST and cess overrides. Returns of unbilled legacy
  receipt lots still take the existing commercial credit fields.

### GSTR-2B reconciliation

Owner and manager requests under `/api/gst-returns/gstr2b` use a GST statement month written `YYYY-MM`.
Reads use History access. Writes use SourceCorrection with a completed source month and an operation ID.

| Method and path | Input or result |
|---|---|
| `POST /imports` | `{ operationId, period, format: "json", document }`. Send the original JSON as the document member. |
| `GET /imports?period=` | Version history for the current GSTIN. |
| `GET /summary?period=` | Current version, outcome counts, portal and books totals, and rematch status. |
| `GET /matches?period=&outcome=&page=&pageSize=` | Paged portal and books comparisons. |
| `GET /cases?period=&status=&outcome=&supplierGstin=&page=&pageSize=` | Paged cases for the registration and month. |
| `GET /cases/{caseId}` | Case evidence, available actions and audit events. |
| `POST /cases/{caseId}/actions` | `operationId`, `expectedVersion`, `action`, `reason`, and evidence IDs when needed. |
| `POST /{period}/rematch` | Reconcile against the current books with `operationId`. |
| `GET /export?period=&kind=&format=xlsx` | `kind=reconciliation` or `kind=ims-advice`. |

Set `GstReturns:Gstr2b:AmountTolerance` and `GstReturns:Gstr2b:DateToleranceDays` to override the default
₹1 inclusive and exact-date comparison. An upload accepts up to 20,000 supported documents with a 16 MiB
request limit. Upload the portal JSON. Excel is available for both report downloads.
Uploads that contain populated, unsupported document sections are refused to preserve the current complete import.

### GSTR-3B worksheet

Owner and manager reads use `/api/gst-returns/gstr3b`. Select `period=YYYY-MM` for monthly shops or
`YYYY-QN` for a calendar-aligned QRMP quarter.

- `GET ?period=` returns current, prepared and filed figures where available.
- `GET /export?period=&format=xlsx|pdf&view=current|filed` exports the same view and figures hash.
  A filed return defaults to the filed snapshot.
- `POST /{period}/adjustments` records an audited adjustment with an operation ID, row, basis, tax amounts
  and reason. `POST /adjustments/{id}/reverse` offsets it with a new event. Both use SourceCorrection access.
- Owners record preparation and external filing through the existing GST return endpoints. A changed hash
  requires a fresh preparation. Filed adjustments are read-only.

`GstReturns:Gstr3b:DifferenceThreshold` defaults to ₹1.00. The worksheet shows exact paise differences
and highlights amounts above this threshold. For a walkthrough, see the
[local worksheet testing guide](../../frontend/intelibill/tests/gstr3b-manual.md).

## Build, run, test

NuGet vulnerability auditing remains enabled. Infrastructure explicitly references the patched cryptography
package used by IdentityModel; keep its security floor in the root `Directory.Packages.props`. Docker SDK and
runtime digests move together across all backend images.

Run from the repository root.

```bash
dotnet build src/backend/intelibill/Intelibill.slnx
dotnet run --project src/backend/intelibill/Intelibill.Api               # http://localhost:5277

dotnet test --project tests/backend/intelibill/unit/Intelibill.Domain.Unit.Tests/Intelibill.Domain.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Application.Unit.Tests/Intelibill.Application.Unit.Tests.csproj
dotnet test --project tests/backend/intelibill/unit/Intelibill.Api.Unit.Tests/Intelibill.Api.Unit.Tests.csproj
scripts/dev/test-integration.sh                                           # Docker required
scripts/dev/test-integration.sh -- --filter-class '*SalesPostingTests'
```

The integration script generates the Wolverine handlers ahead of time (cached per API under
`.cache/wolverine-codegen/`) and removes them afterwards.

In the `Production` environment the API loads only pre-generated handlers and refuses to start if one is missing.
The `Dockerfile` generates them. To publish outside Docker, first run
`dotnet run --project src/backend/intelibill/Intelibill.Api --no-launch-profile -c Release -- codegen write`; the
output (`Intelibill.Api/Internal/Generated/`) is gitignored and never committed.

To rebuild daily audit Azure Tables from the immutable Blob archive, run `audit-rebuild-table`
(`--from-day yyyy-MM-dd`, optional `--to-day`, optional `--shop <uuid>`):
`dotnet run --project src/backend/intelibill/Intelibill.Api -- audit-rebuild-table --from-day yyyy-MM-dd`.

A change must pass the unit tests of every layer it touches and the integration tests for its area. A change to
locking, transactions, dependency registration or persistence must pass the whole integration suite. When you add
or change a classified entry point, update the enforcement inventory that `LicenceActionClassificationTests`
checks (`tests/backend/intelibill/integration/Intelibill.Integration.Tests/licence-action-classification-inventory.tsv`).

## Shop GST lookup

A signed-in account creating its first shop or an additional shop can call `POST /api/shops/gst-lookup` with a GSTIN
(first-shop accounts before they have an active shop; existing-shop accounts authorized on their active source shop).
The endpoint returns the prefill fields and a short-lived lookup ID. A 202 response carries `Retry-After` when the
provider is still preparing the registration.

`POST /api/shops` accepts the optional `gstLookupId` with the reviewed shop form. Shop creation stores the
complete Finder JSON, GSTIN, provider and lookup time together with the shop in the same transaction. The
original lookup is kept separately from the reviewed shop fields. Manual creation omits the lookup ID.

For Docker, set the Finder's provider key in the gitignored root `.env`. The merchant backend uses the
existing `HsnService` internal connection. [Finder configuration](../hsn-finder-ai/README.md#local-docker-stack)

## Supplier and customer GST lookup

`POST /api/parties/gst-lookup` accepts a GSTIN and a `partyType` of `customer` or `supplier` in an active shop
session. Supplier lookup requires the owner role. The endpoint returns the same preview and pending response
as first-shop lookup. The lookup ID is scoped to the user, session, shop, party type and GSTIN.

When a create request includes a lookup ID, the reviewed record and the complete Finder JSON are saved in the
same transaction. The snapshot belongs to the record created through the form. An owner can also create a
counterpart record in that transaction. Customer-to-supplier creation requires a supplier address, state, city
and PIN. Supplier-to-customer creation requires a phone number and creates the customer without credit.

## Local configuration

`appsettings.json` holds defaults with blank secrets. Put local values in
`Intelibill.Api/appsettings.Development.json` (gitignored; create it). The `backend` service in the root
`docker-compose.yml` sets a complete working local configuration and is the reference for the values below.

| Section | Purpose |
|---|---|
| `Database` | `Host`, `Port`, `Database`, `Username`, `Password`, `MaxPoolSize` (default `12`), `MaxAutoPrepare` (default `64`; set `0` behind a transaction-mode pooler without prepared-statement support). On Azure set `UseEntraAuth=true` and `ManagedIdentityClientId`. `RequireRestrictedRuntimeRole` refuses a schema-owner login; it is off by default in Development, so connect as `intelibill_app` to exercise row-level security. |
| `Jwt` | `Secret`, `Issuer`, `Audience` for local HMAC signing. On Azure `SigningMode` is Key Vault with `KeyVaultKeyId`. |
| `Identity:OutboxKey` | Base64 32-byte key that encrypts queued identity mail and SMS. Required when `Email:Enabled` is true. |
| `Email` | SMTP for identity mail. `LocalCapture=true` (Mailpit) only in Development/Testing. |
| `RateLimiting` | `BucketKey`: base64 32-byte HMAC key shared by all replicas. `RelaxEndpointPolicies` only in Development/Testing. |
| `App:BaseUrl`, `Cors` | Web origin used in links, and allowed browser origins. |
| `HsnService` | `BaseUrl` and `ApiKey` of the [intelliBill GST Info Finder](../hsn-finder-ai/README.md). |
| `ProductLookup` | Barcode master API base URL and key. |
| `EntitlementDelivery`, `MerchantBillingDelegation`, `ShopAffiliationDelivery`, `ShopTrialDelivery` | Licensing peer origin and the signing and verification keys for each signed channel. `EntitlementDelivery:ReconciliationSeconds` sets how often a shop asks for a fresh snapshot. |
| `Licensing` | `EnforcementEnabled` (default `false`, omitted from `appsettings*.json`): enables licence enforcement for all shops and one-way `enforcement_activated_at` persistence on projections and sweep. Turning it off pauses new activations without releasing already-enforced shops. |
| `BillingChangeHints` | `Enabled` (default true) and `IdleRecheckSeconds` (default 300) for live billing screens. |
| `InvitationOnboarding` | `Enabled` (default true): invite an email that has no account yet. |
| `FileStorage` | `Provider` (`LocalFilesystem` default or `AzureBlob`), `LocalRootPath`, `BlobServiceUri` (`https://` + Managed Identity in deployed environments), `ContainerName` (`tenant-files`), `ManagedIdentityClientId`, `TempDirectory`, `ExportRetentionHours` (default `168`, range `1..192`, kept within the 8-day blob lifecycle rule for `exports/`). Local Azurite emulator options `ConnectionString` and `CreateContainerIfNotExists` are only permitted in Development/Testing (used by `docker-compose.yml`). |
| `ExportJobs` | `MaxConcurrentJobs` (default `1`, range `1..4`), `LeaseDurationSeconds` (default `300`), `MaxAttempts` (default `2`), `MaxActiveJobsPerShop` (default `5`), `FallbackSweepSeconds` (default `30`), `RetentionSweepMinutes` (default `30`). |
| `Audit` | `Provider` (`Azure` default, or `Disabled` in Development/Testing only), `BlobServiceUri` & `TableServiceUri` (`https://` + Managed Identity in deployed environments), `ContainerName` (`audit`), `TableNamePrefix` (`audit`), `ManagedIdentityClientId`, `ShipIntervalMinutes` (default `15`, range `1..60`), `MaxBatchEvents` (default `500`, range `50..2000`), `MaxBatchesPerShopPerRun` (default `10`, range `1..100`), `SearchWindowDays` (default `7`, range `1..7`), `LagAlertMultiplier` (default `2`, range `1..10`). Local Azurite options `ConnectionString` and `CreateIfNotExists` (plus `Provider=Disabled`) are refused at startup outside Development and Testing. |
| `Observability` | Logging level, PII masking, tracing and exporter settings. |

## Migrations

The API never migrates at startup. `docker compose --profile full up` applies migrations and runtime grants
for the local stack. To work from the host, the design-time factory reads `Database` from
`appsettings.Development.json` or `Database__*` environment variables:

```bash
dotnet ef migrations add <Name> \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api

dotnet ef database update \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api
```

Deployed environments run migrations from the `Dockerfile.migrate` bundle: see the
[Dev release procedure](../../../.tofu/README.md#publish-and-deploy-the-applications).

## PostgreSQL persistence

Mapped-table row locks use the shared PostgreSQL query tags and command interceptor. Lock acquisitions remain
at repository call sites, including `FOR NO KEY UPDATE` where foreign-key-only inserts must not queue.
Transaction-local session values and advisory locks use `Intelibill.Shared.Web.Persistence`; no setting is
session-persistent. Payment allocation locks still write unchanged values where advancing `xmin` is required
to reject a previously read, stale supplier-bill or receipt-lot mutation.


### Persistence mapping checks

All 139 application tables have EF mappings; the 29 existing SQL-only records exclude their tables
from migrations. The integration suite checks catalogue parity and all signed-channel RLS policies.

`MappedEntitiesMatchPostgreSqlCatalogTests` runs against a migrated PostgreSQL database; no schema
changes or additional packages are required for these mappings.

### Statement-local mapped writes and SQL governance

Plain SQL-only record inserts use an isolated `StatementWriteContext` on the caller's exact connection
and transaction. Each store explicitly adds and saves its own row at the original write site; unrelated
tracked work and audit staging remain on the owner context. PostgreSQL constant defaults are supplied
explicitly where an INSERT-only runtime role cannot read them through `RETURNING`.

`RawSqlJustificationGuardTests` checks every non-migration backend source file in this project for SQL
justifications, dynamic `*Raw*` arguments, and exact per-member invocation counts. The adjacent
`Architecture/raw-sql-sites.txt` is a reviewed ratchet: adding a site or removing a stale entry must be
explicit. Comments prefixed `Pending EF conversion:` identify legacy projections or writes, not approved
PostgreSQL primitives. Existing read-only views are keyless EF mappings, not new database objects.

GSTR-2B reconciliation case locks apply their caller-supplied cap after deterministic ID ordering and before
`FOR UPDATE`; rows outside that page remain available to other transactions.

## GST Returns registration capability

Shop details and successful tax-profile updates expose `canUseGstReturns`, derived from the saved Regular regime
and a normalized, checksum-valid GSTIN. The GST Returns overview uses the same rule. This flag does not grant
access: membership, role and licence checks remain authoritative. Deploy the API field before the web gate.

### Online receipts for unregistered sellers

A shop with a saved **Unregistered** seller profile uses its final selling price for online sales.
Checkout ignores legacy GST defaults on sale lines and issues a numbered receipt with the
unregistered declaration. The setup sample uses the same pricing and does not allocate a number.

### Offline receipts for unregistered sellers

Deploy the online and offline final-price changes together. Deploy the merchant API before serving the new web
bundle so it can read frozen receipt particulars during sync and support recovery. A new unregistered offline
receipt uses the seller on the signed permit's lease and retains its issue date, amount and number when posted.
Sync accepts frozen receipt particulars only under a lease issued to an unregistered seller.

### Catalogue and receiving for unregistered shops

The API uses the saved shop's `salesGstMode` on catalogue writes and stock intake. New products, services
and lots use zero sales GST in `NoGst` mode. A service's price or a lot's sales price is the final
selling price. Product, service and lot edits preserve saved sales GST and HSN/SAC metadata in NoGst mode.
Item and service PATCH requests can omit the sales GST fields together to preserve them under any registration.
Single intake, bulk intake and purchase-order receiving keep the entered purchase cost, supplier
and `purchaseTaxIncluded`. Supplier bills still record printed GST amounts and ITC evidence independently.
