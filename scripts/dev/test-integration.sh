#!/usr/bin/env bash
# Runs the merchant or licensing integration tests against pre-generated Wolverine handlers,
# the way the deployed images run: the handler classes are generated, compiled
# into each API, and loaded as-is instead of being compiled again in every API
# host the suite starts. Faster and lighter than a plain `dotnet test`, which
# stays correct but compiles handlers at run time.
#
# The merchant suite starts the merchant API; the licensing suite starts both APIs, so
# it generates the handlers of both. The generated sources are rebuilt whenever an API's
# backend changes and removed again afterwards, so they can never be stale and never reach
# a commit. Generation output is cached per API under .cache/wolverine-codegen/<api>/, keyed
# by a fingerprint of every input that can change it (that API's backend and the shared
# backend sources, project and package files, the SDK pin), so repeated runs of an
# unchanged backend skip the generation step. INTEGRATION_CODEGEN_CACHE=0 always regenerates.
#
# Usage: scripts/dev/test-integration.sh [--licensing] [test runner options]
# This script builds Debug binaries. Pass MTP / xUnit v3 options here.
#   scripts/dev/test-integration.sh -- --filter-class "*SalesPostingTests"
#   scripts/dev/test-integration.sh --licensing -- --filter-class "*CommerceContinuityTests"
#   INTEGRATION_TEST_PARALLELISM=2 scripts/dev/test-integration.sh
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cache_root="${repository_root}/.cache/wolverine-codegen"
merchant_api=src/backend/intelibill/Intelibill.Api
licensing_api=src/backend/licensing/Intelibill.Licensing.Api
tests="${repository_root}/tests/backend/intelibill/integration/Intelibill.Integration.Tests/Intelibill.Integration.Tests.csproj"
suite=merchant
if [[ "${1:-}" == "--licensing" ]]; then
  tests="${repository_root}/tests/backend/licensing/integration/Intelibill.Licensing.Integration.Tests.csproj"
  suite=licensing
  shift
fi

# Both APIs' generated folders, whichever suite runs: an interrupted earlier run may have left one behind.
cleanup() {
  local project
  for project in "${merchant_api}" "${licensing_api}"; do
    rm -rf "${repository_root}/${project}/Internal/Generated"
    # codegen creates Internal/ when it is missing; leave no empty folder behind.
    rmdir "${repository_root}/${project}/Internal" 2>/dev/null || true
  done
}
trap cleanup EXIT

# Hash of every file that can change an API's generated handlers. Paths are part of the
# hash, so a rename or move invalidates the cache as well as an edit.
codegen_fingerprint() {
  local backend="$1"
  local project="$2"
  (
    cd "${repository_root}"
    {
      find "${backend}" src/backend/shared \
        \( -name bin -o -name obj -o -path "${project}/Internal/Generated" \) -prune -o \
        -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' -o -name '*.targets' -o -name '*.json' \) -print0
      printf '%s\0' Directory.Build.props Directory.Packages.props global.json
    } | LC_ALL=C sort -z | xargs -0 shasum -a 256 | shasum -a 256 | cut -c1-32
  )
}

generate_handlers() {
  local project="$1"
  dotnet run --project "${repository_root}/${project}" --no-launch-profile -- codegen write
}

# Writes one API's handlers into its Internal/Generated folder, from the cache when it holds them.
provide_handlers() {
  local name="$1"
  local backend="$2"
  local project="$3"
  local generated="${repository_root}/${project}/Internal/Generated"
  if [[ "${INTEGRATION_CODEGEN_CACHE:-1}" == "0" ]]; then
    generate_handlers "${project}"
    return
  fi

  local api_cache="${cache_root}/${name}"
  local entry
  entry="${api_cache}/$(codegen_fingerprint "${backend}" "${project}")"
  if [[ -f "${entry}/complete" ]]; then
    echo "Reusing the ${name} Wolverine handlers generated for this backend (${entry})."
    mkdir -p "$(dirname "${generated}")"
    cp -Rp "${entry}/Generated" "${generated}"
    return
  fi

  generate_handlers "${project}"
  mkdir -p "${api_cache}"
  local staging
  staging="$(mktemp -d "${api_cache}/.staging.XXXXXX")"
  cp -Rp "${generated}" "${staging}/Generated"
  touch "${staging}/complete"
  # Another run may have published the same entry meanwhile; either copy is identical.
  if [[ -e "${entry}" ]] || ! mv "${staging}" "${entry}" 2>/dev/null; then
    rm -rf "${staging}"
  fi
  # Keep the five most recent backends of this API.
  ls -1td "${api_cache}"/*/ 2>/dev/null | tail -n +6 | while IFS= read -r stale; do
    rm -rf "${stale}"
  done
}

cleanup
provide_handlers merchant src/backend/intelibill "${merchant_api}"
if [[ "${suite}" == "licensing" ]]; then
  provide_handlers licensing src/backend/licensing "${licensing_api}"
fi
dotnet build "${tests}"

DOTNET_hostBuilder__reloadConfigOnChange=false INTEGRATION_TEST_PREGENERATED_HANDLERS=1 dotnet test --project "${tests}" --no-build "$@"
