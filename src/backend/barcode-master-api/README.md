# Barcode Master API

Standalone ASP.NET Core MVC service that stores and looks up product records by barcode in PostgreSQL, falling back to Open Food Facts on single-barcode misses. It lives inside the [intelibill monorepo](../../../README.md) with its own solution (`BarcodeAPI.sln`, also listed in root `Intelibill.slnx`) and shares no code with the other backends.

- SDK is pinned in the root `global.json`; target frameworks and package versions are pinned directly in each `.csproj` (`Dapper` is not used — persistence uses EF Core + Npgsql with one parameterized `UNNEST` batch insert).
- Local `Directory.Build.props` and `Directory.Packages.props` (here and in `tests/backend/barcode-master-api/`) isolate this service from root build settings and Central Package Management; keep those copies identical and never add this service's packages to the root `Directory.Packages.props`.
- Working notes and quirks: [AGENTS.md](AGENTS.md) and [architecture_doc/architecture.md](architecture_doc/architecture.md).

## Configuration

Committed `appsettings.json` defines only logging and `OpenFoodFacts` defaults. Supply `ConnectionStrings:DefaultConnection`, `Jwt:Secret`, `Jwt:Issuer`, `Jwt:Audience`, and `Authentication:ApiKey` (sent in `X-API-Key`; API-key auth fails closed while unset) via gitignored `appsettings.Development.json`, user secrets, or environment variables. `Properties/launchSettings.json` is gitignored, so bind ports via `ASPNETCORE_URLS` or a local profile. OpenAPI is mapped in `Development` only.

## Build, run, test

Run from the repository root:

```bash
dotnet build src/backend/barcode-master-api/BarcodeAPI.sln
dotnet run --project src/backend/barcode-master-api/BarcodeAPI.Api
dotnet test --solution src/backend/barcode-master-api/BarcodeAPI.sln
dotnet test --project tests/backend/barcode-master-api/BarcodeAPI.Api.Tests/BarcodeAPI.Api.Tests.csproj
```

Controller and Open Food Facts client tests use in-memory fakes; `ProductRepositoryTests` starts an isolated PostgreSQL Docker container (Docker required; never touches your local database).

Migrations never run at startup:

```bash
dotnet ef database update \
  --project src/backend/barcode-master-api/BarcodeAPI.Infrastructure \
  --startup-project src/backend/barcode-master-api/BarcodeAPI.Api
```

## CI

[`.github/workflows/barcode-master-api-ci.yml`](../../../.github/workflows/barcode-master-api-ci.yml) builds (`Release`) and tests `BarcodeAPI.sln` on changes to this service, its tests, the workflow, or `global.json`. There is no Dockerfile or deployment workflow for this service.
