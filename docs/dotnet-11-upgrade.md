# .NET 11 upgrade and rollback

The merchant, licensing, Barcode and HSN services, their shared libraries, test projects and onboarding fixture target `net11.0`. The SDK pin is 11.0.100 with `latestMinor` roll-forward. The Linux images use digest-pinned SDK and ASP.NET runtime manifests. Existing PostgreSQL databases stay on their current schema and receive migrations only through the explicit jobs.

## Build and verify

Use the SDK selected by `dotnet --version` from the repository root. A machine with separate SDK installations must put the .NET 11 host on PATH for current builds. The historical admin-recovery harness also requires the archived .NET 10 host.

| Check | Command from the repository root |
| --- | --- |
| Restore the 25-project solution | `dotnet restore Intelibill.slnx` |
| Generate production merchant handlers | `dotnet run --project src/backend/intelibill/Intelibill.Api --no-launch-profile -c Release --no-restore -- codegen write` |
| Compile with generated handlers | `dotnet build Intelibill.slnx -c Release --no-restore` |
| Build the 26th project | `dotnet build tests/release/Intelibill.Onboarding.Fixture -c Release` |
| Merchant and licensing PostgreSQL suites | Run `scripts/dev/test-integration.sh`, then `scripts/dev/test-integration.sh --licensing`. The scripts share the generated handler directory. |
| Barcode and HSN tests | `dotnet test src/backend/barcode-master-api/BarcodeAPI.sln -c Release` and `dotnet test src/backend/hsn-finder-ai/Sankra.HsnFinder.sln -c Release` |
| Build the five .NET container images | `docker compose --profile full build backend licensing-api hsn-finder merchant-migrate licensing-migrate` |
| Guided onboarding through checkout and second-shop isolation | From `src/frontend/intelibill`, run `bun run build && bun run audit:ui:onboarding` with Docker running. |
| Exercise new and existing volumes | `scripts/dev/test-licensing-stack.sh` on a dedicated local Compose project |

The root solution also includes the three merchant unit suites and both shared-library consumer suites. Run those projects with `dotnet test -c Release`. The project READMEs list their paths and the individual service commands.

## Verification recorded on 30 November 2026

The root solution and the standalone fixture built in Release with zero warnings and errors. The .NET suites recorded 5,966 passes, zero failures and 55 skipped opt-in licensing scenarios.

| Suite | Passed | Skipped |
| --- | ---: | ---: |
| Merchant domain, application and API unit tests | 2,877 | 0 |
| Merchant PostgreSQL integration | 1,760 | 0 |
| Licensing integration, including the Chromium MFA and session revocation scenario | 1,255 | 55 |
| Shared consumer regressions | 27 | 0 |
| Barcode and HSN | 47 | 0 |

NuGet reported zero known advisories for direct and transitive packages in both the root solution and the separate onboarding fixture. Four shipping Compose browser checks passed across enrollment and restart. Merchant and licensing EF contexts reported no pending model changes. The database and signing key checks included reading a persisted shop and validating a session issued by the other runtime in both directions.

The guided onboarding browser scenario passed through owner verification, shop creation, stock receipt, sign-out and sign-in, cash checkout, receipt printing and second-shop isolation. The separate merchant UI release audit remains incomplete. The Escalated control was clipped and the staff billing keyboard test timed out at 320 px on both the upgrade and its pre-upgrade revision. The broader matrix was stopped after those failures reproduced.

## Compatibility decisions

- Merchant, Barcode and HSN publish OpenAPI 3.2. The side-by-side merchant comparison found the same 244 paths, 280 operations and 167 component schemas. The specification version and top-level tag metadata changed. Consumers that parse the schema need a reader that supports OpenAPI 3.2.
- Wolverine 6 uses a separate runtime compiler. The merchant and Barcode hosts register it explicitly. Production merchant images still use generated handlers. The Roslyn package pins keep runtime compilation and EF design-time tools on one compatible release.
- EF Core and Npgsql 11 expose transient database errors differently. A stale row still follows the optimistic concurrency path. A database transaction failure during offline posting reaches the request boundary so the same recorded envelope can be retried. A verified serialization failure returned the same error on .NET 10 and 11, then produced one sale on retry and a duplicate acknowledgement on replay.
- SkiaSharp managed and native packages must use matching versions. The Linux verification generated a barcode label PDF from the published merchant image. The workbook comparison preserved the stored decimal text and formula results across the runtime upgrade.
- EF tracing uses the latest published version of the existing prerelease package. The export processor removes SQL text, bound parameters and exception details. The test projects use the latest release of their existing `xunit` package, 2.9.3, with the 4.0.1 Visual Studio adapter.

## Platform verification

Both migration images built for Linux arm64 and amd64. Both bundles migrated a fresh PostgreSQL database on native arm64. Under amd64 emulation on Apple Silicon, licensing migrated with default settings. The merchant bundle required disabling CoreCLR optimizations for the emulator. The previous .NET 10 merchant bundle also crashed under the same emulator. Use a native x64 host for the final amd64 rollout check.

## Rollout and rollback

1. Record the running image digests. Retain the previous images, application settings, signing keys and data-protection key ring for the rollback window.
2. Build both services and migration bundles from the same revision. Apply the migration jobs to a copy of the current databases and verify the migration IDs, grants, readiness and runtime role behavior. Repeat with fresh databases to verify initial installation.
3. Roll out the new revisions and check an existing session, a shop read, an offline replay and a rendered barcode PDF. Monitor the established API error codes, including conflicts and temporary database failures.
4. To roll back this runtime upgrade, redeploy the recorded images against the same databases and key ring. Verify that the old services accept an existing session and can read committed records. The upgrade introduces no schema migration.

The separate project and operational documentation covers tenant policies, system identities and the existing migration baseline. [Merchant architecture](../src/backend/intelibill/architecture_doc/architecture.md) · [Licensing rollout](licensing-rollout.md)
