#!/usr/bin/env bash
# Maps changed paths to the validation each project owns, so a change runs the
# tests of the projects it can affect and nothing else.
#
# Reads changed paths on stdin, one per line, and prints GitHub Actions outputs:
#
#   merchant_web=true|false
#   admin_web=true|false
#   licensing_backend=true|false
#   backend_suites=[{"name":"merchant","roots":"tests/backend/intelibill ..."}]
#   images=[{"name":"api","dockerfile":"...","tag":"intelibill-api-pr"}]
#   release_images=[{"name":"api","dockerfile":"..."}]
#
# Run with --all to select everything (manual runs, or when the changed range
# cannot be determined).
#
# Ownership follows the directory layout, with shared code fanning out to every
# consumer:
#
#   merchant backend    src/backend/intelibill, tests/backend/intelibill,
#                       tests/release
#   licensing backend   src/backend/licensing, tests/backend/licensing,
#                       tests/contracts/licensing
#   both backends       src/backend/shared, scripts/db, scripts/dev,
#                       docker-compose.yml
#   merchant web        src/frontend/intelibill
#   HSN finder          src/backend/hsn-finder-ai, tests/backend/hsn-finder-ai
#   admin web           src/frontend/licensing
#   both web apps       src/frontend/shared, package.json, bun.lock
#   everything          the workflow and its scripts, root MSBuild/SDK files,
#                       the root solution, .dockerignore
#
# The consumer regression suites in tests/backend/shared run with the merchant
# or licensing suite. A test source file directly in tests/backend/shared is
# compiled into both integration projects, so it selects both backend suites.
# The licensing unit, integration and acceptance projects all sit under
# tests/backend/licensing and run with the licensing suite. Documentation never selects anything.
set -euo pipefail

merchant_backend=false
licensing_backend=false
shared_regressions=false
merchant_web=false
admin_web=false
hsn_finder=false

select_all() {
  merchant_backend=true
  licensing_backend=true
  shared_regressions=true
  merchant_web=true
  admin_web=true
  hsn_finder=true
}

classify() {
  local path="$1"

  case "${path}" in
    *.md | docs/* | */architecture_doc/*) return ;;
  esac

  case "${path}" in
    # The deployment workflow builds nothing; the contracts job checks it on every run.
    .github/workflows/deploy-dev.yml) return ;;
  esac

  case "${path}" in
    .github/workflows/build.yml | .github/scripts/* | \
      Directory.Build.props | Directory.Packages.props | global.json | \
      Intelibill.slnx | .dockerignore)
      select_all
      ;;
    .editorconfig | Directory.Build.targets | scripts/quality/SourceSizeAnalyzer.cs)
      merchant_backend=true
      licensing_backend=true
      hsn_finder=true
      ;;
    src/backend/shared/* | scripts/db/* | scripts/dev/* | docker-compose.yml)
      merchant_backend=true
      licensing_backend=true
      ;;
    src/backend/intelibill/* | tests/backend/intelibill/* | tests/release/*)
      merchant_backend=true
      ;;
    src/backend/licensing/* | tests/backend/licensing/* | tests/contracts/licensing/*)
      licensing_backend=true
      ;;
    # Merchant backend unit tests and the merchant web specs both read these contracts.
    tests/contracts/*)
      merchant_backend=true
      merchant_web=true
      ;;
    # Files linked into the merchant and licensing integration projects (IntegrationTestRuntime.cs,
    # RouteInventoryRows.cs and the like) sit directly in tests/backend/shared and compile into both suites.
    tests/backend/shared/*/*)
      shared_regressions=true
      ;;
    tests/backend/shared/*)
      merchant_backend=true
      licensing_backend=true
      shared_regressions=true
      ;;
    src/frontend/shared/* | package.json | bun.lock)
      merchant_web=true
      admin_web=true
      ;;
    src/frontend/intelibill/*)
      merchant_web=true
      ;;
    src/frontend/licensing/*)
      admin_web=true
      ;;
    src/backend/hsn-finder-ai/* | tests/backend/hsn-finder-ai/*)
      hsn_finder=true
      ;;
  esac
}

if [ "${1:-}" = "--all" ]; then
  select_all
else
  while IFS= read -r path || [ -n "${path}" ]; do
    [ -n "${path}" ] || continue
    classify "${path}"
  done
fi

# The consumer regression suites compile against both backends, so they ride
# along with whichever backend suite runs first instead of paying for a build
# of their own. They get their own suite only when nothing else is selected.
suites=()
shared_roots=" tests/backend/shared"
if [ "${merchant_backend}" = true ]; then
  suites+=("{\"name\":\"merchant\",\"roots\":\"tests/backend/intelibill${shared_roots}\"}")
  shared_roots=""
fi
if [ "${licensing_backend}" = true ]; then
  suites+=("{\"name\":\"licensing-1\",\"roots\":\"tests/backend/licensing${shared_roots}\",\"shard\":\"1/2\"}")
  suites+=('{"name":"licensing-2","roots":"tests/backend/licensing/integration","shard":"2/2"}')
  shared_roots=""
fi
if [ -n "${shared_roots}" ] && [ "${shared_regressions}" = true ]; then
  suites+=('{"name":"shared","roots":"tests/backend/shared"}')
fi
if [ "${hsn_finder}" = true ]; then
  suites+=('{"name":"hsn-finder","roots":"tests/backend/hsn-finder-ai"}')
fi

images=()
release_images=()
merchant_release=false
licensing_release=false
if [ "$merchant_backend" = true ] || [ "$merchant_web" = true ] || [ "$hsn_finder" = true ]; then
  merchant_release=true
fi
if [ "$licensing_backend" = true ] || [ "$admin_web" = true ]; then
  licensing_release=true
fi

image() {
  local name="$1" dockerfile="$2" tag="$3" validate="$4" release="$5" package="${6:-$1}"
  if [ "$validate" = true ]; then
    images+=("{\"name\":\"$name\",\"dockerfile\":\"$dockerfile\",\"tag\":\"$tag\"}")
  fi
  if [ "$release" = true ]; then
    release_images+=("{\"name\":\"$package\",\"dockerfile\":\"$dockerfile\"}")
  fi
}
image api src/backend/intelibill/Dockerfile intelibill-api-pr "$merchant_backend" "$merchant_release"
image migrate src/backend/intelibill/Dockerfile.migrate intelibill-migrate-pr "$merchant_backend" "$merchant_release"
image licensing-api src/backend/licensing/Dockerfile intelibill-licensing-api-pr "$licensing_backend" "$licensing_release"
image licensing-migrate src/backend/licensing/Dockerfile.migrate intelibill-licensing-migrate-pr "$licensing_backend" "$licensing_release"
image web src/frontend/intelibill/Dockerfile intelibill-web-pr "$merchant_web" "$merchant_release"
image admin-web src/frontend/licensing/Dockerfile intelibill-admin-web-pr "$admin_web" "$licensing_release" licensing-web
image hsn-finder src/backend/hsn-finder-ai/Dockerfile intelibill-hsn-finder-pr "$hsn_finder" "$merchant_release"

join() {
  local IFS=,
  printf '[%s]' "$*"
}

printf 'merchant_web=%s\n' "${merchant_web}"
printf 'admin_web=%s\n' "${admin_web}"
printf 'licensing_backend=%s\n' "${licensing_backend}"
printf 'backend_suites=%s\n' "$(join "${suites[@]+"${suites[@]}"}")"
printf 'images=%s\n' "$(join "${images[@]+"${images[@]}"}")"
printf 'release_images=%s\n' "$(join "${release_images[@]+"${release_images[@]}"}")"
