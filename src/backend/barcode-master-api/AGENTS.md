# Barcode Master API — Agent Notes

Setup and commands: [README.md](README.md). Design and quirks: [architecture_doc/architecture.md](architecture_doc/architecture.md). Repository-wide code rules in [`.agents/rules/maintainability.md`](../../../.agents/rules/maintainability.md) apply here too.

- **Controllers only**: add HTTP endpoints as MVC controller actions under `BarcodeAPI.Api/Controllers`; never map Minimal API endpoints in `Program.cs`.
- **Isolated build and packages**: local `Directory.Build.props` and `Directory.Packages.props` (here and under `tests/backend/barcode-master-api/`) disable root build settings and Central Package Management. Keep those copies identical, pin package versions in each `.csproj`, and never add this service's packages to the root `Directory.Packages.props`.
- **Raw SQL ratchet**: `RawSqlJustificationGuardTests` requires a leading `// Raw SQL reason:` comment with at least 20 explanation characters on every SQL call (or its single-purpose method) and pins the exact site and invocation count — currently only the single parameterized `UNNEST` batch insert in `ProductRepository.AddBatchAsync`. Update the ratchet deliberately when removing a site and never add unparameterized SQL.
