# intelliBill GST Info Finder

Stateless ASP.NET Core service that suggests HSN codes and GST rates using an OpenAI-compatible model and looks up GST registrations by GSTIN through a configurable upstream provider (`IndiaCos` or `GstinApi`). Deployment identifiers retain their historical names (`hsn-finder` in Docker Compose, `intelibill-dev-hsn-finder` in Azure, and `HsnService` in merchant API settings).

It shares no code with the other backends. Target framework and package versions are pinned in its `.csproj` files (SDK in root `global.json`), and local `Directory.Build.props` / `Directory.Packages.props` disable root build settings and Central Package Management — never add its packages to the root `Directory.Packages.props`.

Contracts, security rules, and operational traps: [architecture_doc/architecture.md](architecture_doc/architecture.md).

## Build, run, test

Run from the repository root:

```bash
dotnet build src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
dotnet run --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj   # http://localhost:5000
dotnet test --solution src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
```

The API reference is served at `/scalar/v1` without authentication.

## Configuration traps

Option defaults live in `Sankra.HsnFinder.Api/appsettings.json` and the bound `*Options` classes:

- **Fail-closed startup**: the host refuses to start without `Ai:ApiKey` or `Ai:Model`, with an `Ai:Endpoint` that is not an absolute `http(s)` URL, or with an invalid `Ai:ReasoningEffort` (set `Ai:Api=ChatCompletions` and `Ai:WebSearch:Enabled=false` for providers without the OpenAI Responses API or hosted web search). If the selected `GstLookup:Provider` lacks its API key, GST lookups return `503` while the host stays up.
- **Local secret precedence trap**: gitignored `Sankra.HsnFinder.Api/appsettings.secrets.json` (copy from `appsettings.secrets.json.example`) and `dotnet user-secrets` are loaded **after** environment variables and override them:

  ```bash
  dotnet user-secrets set "Ai:ApiKey" "<provider key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
  dotnet user-secrets set "Ai:Model" "<model>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
  dotnet user-secrets set "ApiKey:Key" "<shared service key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
  dotnet user-secrets set "GstLookup:IndiaCos:ApiKey" "<IndiaCos key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
  ```

## Local Docker stack

`docker compose --profile full up -d --build` runs `hsn-finder` on `http://127.0.0.1:5279` and wires the merchant API to it using `INTELIBILL_HSN_*` and `INTELIBILL_GST_LOOKUP_*` from the gitignored root `.env` (see `docker-compose.yml`).

## Azure Dev

Released with the merchant stack before the merchant API as the internal Container App `intelibill-dev-hsn-finder`. Secret names and initial provisioning (`enable_hsn_finder_secrets = false` before Key Vault secrets exist; secret rotations require an app restart) are documented in the [Dev runbook](../../../.tofu/README.md).
