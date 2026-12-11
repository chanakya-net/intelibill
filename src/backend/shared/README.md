# Shared Backend Libraries

Three non-deployable class libraries compiled into both the [merchant API](../intelibill/architecture_doc/architecture.md) and the [licensing service](../licensing/architecture_doc/architecture.md): versioned wire contracts (`Intelibill.Shared.Contracts`), credential and signed-assertion primitives (`Intelibill.Shared.Security`), and host infrastructure for safe errors, redacted logging/tracing, PostgreSQL persistence, leased HTTP outbox delivery, and Wolverine registration (`Intelibill.Shared.Web`).

Design, persistence primitives, and security invariants: [architecture_doc/architecture.md](architecture_doc/architecture.md).

## Build

```bash
dotnet build Intelibill.slnx                                    # all backends, shared, and tests
dotnet build src/backend/intelibill/Intelibill.slnx            # merchant backend + shared
dotnet build src/backend/licensing/Intelibill.Licensing.slnx   # licensing service + shared
```

## Test

Shared libraries are verified through two consumer regression suites (listed in root `Intelibill.slnx` only; Docker required for Testcontainers PostgreSQL and real merchant/licensing hosts):

```bash
dotnet test --project tests/backend/shared/SafeDiagnosticsConsumerRegressionTests/Intelibill.Shared.SafeDiagnosticsConsumerRegressionTests.csproj
dotnet test --project tests/backend/shared/SharedSecurityConsumerRegressionTests/Intelibill.Shared.SharedSecurityConsumerRegressionTests.csproj
```

`Intelibill.Api.Unit.Tests` (`Logging/` and `Middleware/ExceptionHandlingMiddlewareTests.cs`) also covers `Shared.Web` unit behavior.

Consumer test factories compile Wolverine handlers at run time on cold builds; set `INTEGRATION_TEST_PREGENERATED_HANDLERS=1` only when API assemblies were built with pre-generated handlers (production hosts still refuse missing generated handlers outside `Development`).

## Rules for changing these libraries

- Every change affects both backends: build root `Intelibill.slnx`, run both consumer regression projects, and run touched merchant/licensing suites.
- `Contracts/V1` types define the wire format between independently deployed services — never break JSON property names, paths, shapes, or bounds for an existing `V1` contract.
- Never weaken redaction, safe-error mapping, or signed-assertion verification ([security invariants](architecture_doc/architecture.md#security-invariants)).
- If you add a new shared project, add it to all three `.slnx` files and to the `dotnet restore` `COPY` layers in `Dockerfile` and `Dockerfile.migrate` for both merchant and licensing.
