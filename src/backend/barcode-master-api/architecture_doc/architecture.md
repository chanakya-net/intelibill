# Barcode Master API Architecture

Scope: `src/backend/barcode-master-api/` and `tests/backend/barcode-master-api/`. Setup and commands: [../README.md](../README.md).

## Non-obvious quirks and constraints

- **MVC controllers only & template route**: add HTTP endpoints only as MVC controllers under `BarcodeAPI.Api/Controllers` (never Minimal APIs in `Program.cs`). `WeatherForecastController` (`GET /weatherforecast`) remains exposed without authorization.
- **Unwired Wolverine handler**: `Program.cs` registers Wolverine over `BarcodeAPI.Application`, but `ProductsController` calls `IProductRepository` and `IOpenFoodFactsClient` directly without dispatching through Wolverine.
- **Single-lookup-only Open Food Facts fallback & unsaved `200 OK`**: only `GET /api/products/{barcode}` queries Open Food Facts on a local DB miss (`POST /api/products/lookup` and `POST /api/products/batch` are local-DB-only). If saving an Open Food Facts hit locally fails and a re-read still finds no concurrent row (or throws), the endpoint still returns `200 OK` with the unsaved payload.
- **All-or-nothing `UNNEST` batch insert with `200 OK` failure strings**: `POST /api/products/batch` returns `200 OK` with failure entries prefixed `INVALID:`, `DUPLICATE:`, or `INSERT_ERROR:<exception message>`. Because `ProductRepository.AddBatchAsync` runs one parameterized `UNNEST` statement, a DB failure rolls back every candidate row in that batch.
- **`DualAuth` zero clock skew**: `[Authorize(Policy = "DualAuth")]` accepts symmetric JWTs (`Jwt:*` with **zero clock skew**) or fixed-time `X-API-Key` (`Authentication:ApiKey`, failing closed when unset).
- **Unused packages & PascalCase SQL identifiers**: `Serilog`, `Scalar`, `FluentValidation`, `ErrorOr`, `EFCore.NamingConventions`, and `Microsoft.Extensions.Http.Resilience` are referenced in `.csproj` files but unwired — PostgreSQL tables/columns remain PascalCase (`"Products"`, `"Barcode"`), OpenAPI serves JSON without Scalar UI, and `OpenFoodFactsClient` has no retry policy.
- **Test gaps & Roslyn SQL ratchet**: `ProductsControllerTests` calls the controller directly against fakes (no HTTP pipeline/auth integration tests). `RawSqlJustificationGuardTests` pins the exact count and site of raw SQL calls, requiring a `>= 20`-character `// Raw SQL reason:` comment on the single `UNNEST` insert.
