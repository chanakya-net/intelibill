#!/usr/bin/env bash
set -euo pipefail

root="$(git rev-parse --show-toplevel)"
clean="$(mktemp -d)"
# MSBuild/NuGet project identities must not mix macOS /var and /private/var aliases.
clean="$(cd "${clean}" && pwd -P)"
trap 'rm -rf "${clean}"' EXIT

# A separate source-only build cannot inherit generated code or overwrite the normal suite's assemblies.
cd "${root}"
git ls-files -z --cached --others --exclude-standard -- \
  AGENTS.md Intelibill.slnx Directory.Build.props Directory.Packages.props global.json NuGet.Config .editorconfig \
  Directory.Build.targets scripts/quality/SourceSizeAnalyzer.cs src/backend tests/backend scripts/dev \
  | while IFS= read -r -d '' source; do
      if [[ -e "${source}" || -L "${source}" ]]; then
        printf '%s\0' "${source}"
      fi
    done \
  | tar -c -f - --null -T - | tar -x -f - -C "${clean}"
cd "${clean}"
unset INTEGRATION_TEST_PREGENERATED_HANDLERS

dotnet build \
  tests/backend/licensing/integration/Intelibill.Licensing.Integration.Tests.csproj \
  --configuration Release

dotnet test \
  --project tests/backend/licensing/integration/Intelibill.Licensing.Integration.Tests.csproj \
  --configuration Release \
  --no-build \
  --no-restore \
  --filter-method '*Production_without_the_generated_handlers_exits_with_only_the_safe_line'
