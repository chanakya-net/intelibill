#!/usr/bin/env bash
set -euo pipefail

scripts="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
export GITHUB_REPOSITORY=chanakya-net/intelibill GITHUB_RUN_ATTEMPT=2 GITHUB_SHA=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa

reject() {
  if "$@" >"$work/unexpected" 2>/dev/null; then
    printf 'Expected rejection: %s\n' "$*" >&2
    exit 1
  fi
}

jq -n --arg repo "$GITHUB_REPOSITORY" --arg sha "$GITHUB_SHA" '{
  head_repository: {full_name: $repo}, repository: {full_name: $repo}, head_sha: $sha,
  head_branch: "main", path: ".github/workflows/build.yml@main",
  event: "workflow_dispatch", status: "completed", conclusion: "success", run_attempt: 2
}' >"$work/run.json"
manifest="$scripts/dev-release-manifest.sh"
[[ "$(bash "$manifest" verify-run "$work/run.json")" == 2 ]]
other_commit=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
GITHUB_SHA="$other_commit" bash "$manifest" verify-run "$work/run.json" >/dev/null
for changed_field in '.head_branch = "feature"' '.event = "pull_request"' '.conclusion = "failure"' \
  '.status = "in_progress"' '.path = ".github/workflows/other.yml"' '.path = ".github/workflows/deploy-dev.yml@main"' \
  '.head_repository.full_name = "fork/intelibill"' '.head_sha = "different"'; do
  jq "$changed_field" "$work/run.json" >"$work/other.json"
  reject bash "$manifest" verify-run "$work/other.json"
done

# Test available extraction and multi-run resolution across merchant and licensing builds.
digest="$(printf '%064d' 1)"
digest_old="$(printf '%064d' 2)"
image_files=()
old_image_files=()
for image in api web migrate hsn-finder licensing-api licensing-web licensing-migrate; do
  image_files+=("$work/$image.json")
  old_image_files+=("$work/old-$image.json")
  jq -n --arg key "$image" --arg ref "ghcr.io/$GITHUB_REPOSITORY/$image@sha256:$digest" \
    '{($key): $ref}' >"$work/$image.json"
  jq -n --arg key "$image" --arg ref "ghcr.io/$GITHUB_REPOSITORY/$image@sha256:$digest_old" \
    '{($key): $ref}' >"$work/old-$image.json"
done
bash "$manifest" write "$work/release.json" "${image_files[@]}"
all_apps=(merchant-api merchant-web hsn-finder licensing-api provider-console)
both="$(bash "$manifest" select "$work/release.json" 2 "${all_apps[@]}")"
confirmed="$(PUBLISH_COMMIT="$GITHUB_SHA" GITHUB_SHA="$other_commit" bash "$manifest" select "$work/release.json" 2 "${all_apps[@]}")"
[[ "$confirmed" == "$both" ]]
PUBLISH_COMMIT="$other_commit" reject bash "$manifest" select "$work/release.json" 2 merchant-api
merchant="$(bash "$manifest" select "$work/release.json" 2 merchant-api merchant-web hsn-finder)"
licensing="$(bash "$manifest" select "$work/release.json" 2 licensing-api provider-console)"
jq -e 'keys == ["api","hsn-finder","licensing-api","licensing-migrate","licensing-web","migrate","web"]' <<<"$both" >/dev/null
jq -e 'keys == ["api","hsn-finder","migrate","web"]' <<<"$merchant" >/dev/null
jq -e 'keys == ["licensing-api","licensing-migrate","licensing-web"]' <<<"$licensing" >/dev/null
# Each app brings only its own images; an API brings its migration image.
jq -e 'keys == ["web"]' <<<"$(bash "$manifest" select "$work/release.json" 2 merchant-web)" >/dev/null
jq -e 'keys == ["hsn-finder"]' <<<"$(bash "$manifest" select "$work/release.json" 2 hsn-finder)" >/dev/null
jq -e 'keys == ["licensing-web"]' <<<"$(bash "$manifest" select "$work/release.json" 2 provider-console)" >/dev/null
jq -e 'keys == ["api","migrate"]' <<<"$(bash "$manifest" select "$work/release.json" 2 merchant-api)" >/dev/null
jq -e 'keys == ["licensing-api","licensing-migrate"]' <<<"$(bash "$manifest" select "$work/release.json" 2 licensing-api)" >/dev/null
reject bash "$manifest" select "$work/release.json" 1 "${all_apps[@]}"
reject bash "$manifest" select "$work/release.json" 2
reject bash "$manifest" select "$work/release.json" 2 merchant
reject bash "$manifest" select "$work/release.json" 2 hsn-finder hsn-finder
for invalid_manifest in '.commit = "old"' '.images.api = "ghcr.io/other/app:tag"' \
  '.images.api = .images.web' 'del(.images.migrate)' 'del(.images."hsn-finder")' '.images.other = .images.api'; do
  jq "$invalid_manifest" "$work/release.json" >"$work/other.json"
  reject bash "$manifest" select "$work/other.json" 2 "${all_apps[@]}"
  reject bash "$manifest" available "$work/other.json" 2 "${all_apps[@]}"
done
bash "$manifest" write "$work/merchant.json" "${image_files[@]:0:4}"
[[ "$(bash "$manifest" select "$work/merchant.json" 2 merchant-api merchant-web hsn-finder)" == "$merchant" ]]
reject bash "$manifest" select "$work/merchant.json" 2 provider-console
reject bash "$manifest" select "$work/merchant.json" 2 hsn-finder licensing-api
avail_partial="$(bash "$manifest" available "$work/merchant.json" 2 merchant-api licensing-api)"
jq -e '.matched_apps == ["merchant-api"] and (.images | keys == ["api","migrate"])' <<<"$avail_partial" >/dev/null
avail_empty="$(bash "$manifest" available "$work/merchant.json" 2 licensing-api provider-console)"
jq -e '.matched_apps == [] and .images == {}' <<<"$avail_empty" >/dev/null

# Helper to pack dev-release.json into a zip and return its sha256 digest.
make_artifact_zip() {
  local json_src="$1" zip_dst="$2"
  local stage
  stage="$(mktemp -d)"
  cp "$json_src" "$stage/dev-release.json"
  python3 - "$stage/dev-release.json" "$zip_dst" <<'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[2], "w") as zf:
    zf.write(sys.argv[1], arcname="dev-release.json")
PY
  rm -rf "$stage"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$zip_dst" | awk '{print "sha256:" $1}'
  else
    shasum -a 256 "$zip_dst" | awk '{print "sha256:" $1}'
  fi
}

GITHUB_SHA="$other_commit" GITHUB_RUN_ATTEMPT=1 bash "$manifest" write "$work/old-all.json" "${old_image_files[@]}"
merchant_zip_digest="$(make_artifact_zip "$work/merchant.json" "$work/art-200.zip")"
old_all_zip_digest="$(make_artifact_zip "$work/old-all.json" "$work/art-100.zip")"

mkdir -p "$work/ghbin"
cat >"$work/ghbin/gh" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == api ]] || exit 91
endpoint="$2"
case "$endpoint" in
  "repos/$GITHUB_REPOSITORY/actions/workflows/build.yml/runs?branch=main&status=success&per_page=100&page=1")
    cat "$RESOLVE_TEST_WORK/runs-page-1.json"
    ;;
  "repos/$GITHUB_REPOSITORY/actions/workflows/build.yml/runs?branch=main&status=success&per_page=100&page="*)
    printf '{"workflow_runs":[]}\n'
    ;;
  "repos/$GITHUB_REPOSITORY/actions/runs/300/artifacts?name=dev-release-1")
    printf '{"artifacts":[]}\n'
    ;;
  "repos/$GITHUB_REPOSITORY/actions/runs/250/artifacts?name=dev-release-1")
    printf '{"artifacts":[{"id":2501,"name":"dev-release-1","expired":true,"created_at":"2026-12-12T10:00:00Z"}]}\n'
    ;;
  "repos/$GITHUB_REPOSITORY/actions/runs/200/artifacts?name=dev-release-2")
    jq -n --arg d "${MERCHANT_ART_DIGEST}" \
      '{artifacts:[{id:2001,name:"dev-release-2",expired:false,digest:$d,created_at:"2026-12-12T11:00:00Z"}]}'
    ;;
  "repos/$GITHUB_REPOSITORY/actions/runs/100/artifacts?name=dev-release-1")
    if [[ "${HIDE_OLD_ARTIFACT:-false}" == true ]]; then
      printf '{"artifacts":[]}\n'
    else
      jq -n --arg d "${OLD_ART_DIGEST}" \
        '{artifacts:[{id:1001,name:"dev-release-1",expired:false,digest:$d,created_at:"2026-12-12T09:00:00Z"}]}'
    fi
    ;;
  "repos/$GITHUB_REPOSITORY/actions/artifacts/2001/zip")
    cat "$RESOLVE_TEST_WORK/art-200.zip"
    ;;
  "repos/$GITHUB_REPOSITORY/actions/artifacts/1001/zip")
    cat "$RESOLVE_TEST_WORK/art-100.zip"
    ;;
  "repos/$GITHUB_REPOSITORY/environments/dev")
    cat "$RESOLVE_TEST_WORK/environment.json"
    ;;
  *)
    printf 'Unexpected gh api call: %s\n' "$endpoint" >&2
    exit 92
    ;;
esac
SH
chmod +x "$work/ghbin/gh"

jq -n --arg repo "$GITHUB_REPOSITORY" --arg sha_new "$GITHUB_SHA" --arg sha_old "$other_commit" '{
  workflow_runs: [
    {id: 300, head_repository:{full_name:$repo}, repository:{full_name:$repo}, head_sha:$sha_new,
     head_branch:"main", path:".github/workflows/build.yml", event:"push", status:"completed", conclusion:"success", run_attempt:1},
    {id: 250, head_repository:{full_name:$repo}, repository:{full_name:$repo}, head_sha:$sha_new,
     head_branch:"main", path:".github/workflows/build.yml", event:"push", status:"completed", conclusion:"success", run_attempt:1},
    {id: 225, head_repository:{full_name:"fork/intelibill"}, repository:{full_name:$repo}, head_sha:$sha_new,
     head_branch:"main", path:".github/workflows/build.yml", event:"push", status:"completed", conclusion:"success", run_attempt:1},
    {id: 200, head_repository:{full_name:$repo}, repository:{full_name:$repo}, head_sha:$sha_new,
     head_branch:"main", path:".github/workflows/build.yml", event:"push", status:"completed", conclusion:"success", run_attempt:2},
    {id: 100, head_repository:{full_name:$repo}, repository:{full_name:$repo}, head_sha:$sha_old,
     head_branch:"main", path:".github/workflows/build.yml", event:"workflow_dispatch", status:"completed", conclusion:"success", run_attempt:1}
  ]
}' >"$work/runs-page-1.json"

resolve_run() (
  export PATH="$work/ghbin:$PATH" RESOLVE_TEST_WORK="$work"
  export MERCHANT_ART_DIGEST="$merchant_zip_digest" OLD_ART_DIGEST="$old_all_zip_digest"
  export GITHUB_OUTPUT="$work/resolve-output"
  : >"$GITHUB_OUTPUT"
  bash "$scripts/resolve-dev-release.sh" "$@"
)

# Resolving all 5 apps skips run 300 (no manifest), 250 (expired), 225 (fork),
# picks merchant from run 200 (newest) and licensing from run 100 (latest with licensing).
resolve_run "$work/resolved-all.json" "${all_apps[@]}"
jq -e --arg d_new "$digest" --arg d_old "$digest_old" --arg s_new "$GITHUB_SHA" --arg s_old "$other_commit" '
  (.images | keys == ["api","hsn-finder","licensing-api","licensing-migrate","licensing-web","migrate","web"])
  and (.images.api | endswith("@sha256:" + $d_new))
  and (.images.migrate | endswith("@sha256:" + $d_new))
  and (.images.web | endswith("@sha256:" + $d_new))
  and (.images["hsn-finder"] | endswith("@sha256:" + $d_new))
  and (.images["licensing-api"] | endswith("@sha256:" + $d_old))
  and (.images["licensing-migrate"] | endswith("@sha256:" + $d_old))
  and (.images["licensing-web"] | endswith("@sha256:" + $d_old))
  and .sources.api.run_id == "200" and .sources.api.commit == $s_new
  and .sources["licensing-api"].run_id == "100" and .sources["licensing-api"].commit == $s_old
' "$work/resolved-all.json" >/dev/null
grep -q '^images={' "$work/resolve-output"

# Resolving merchant-only stops at run 200 and matches dispatch SHA.
resolve_run "$work/resolved-merchant.json" merchant-api merchant-web
jq -e '(.images | keys == ["api","migrate","web"]) and all(.sources[]; .run_id == "200")' "$work/resolved-merchant.json" >/dev/null

# Reject missing stack, digest mismatch, and unknown apps.
HIDE_OLD_ARTIFACT=true reject resolve_run "$work/resolved-missing.json" licensing-api
(
  export PATH="$work/ghbin:$PATH" RESOLVE_TEST_WORK="$work"
  export MERCHANT_ART_DIGEST="sha256:$(printf '%064d' 9)" OLD_ART_DIGEST="$old_all_zip_digest"
  reject bash "$scripts/resolve-dev-release.sh" "$work/resolved-bad-digest.json" merchant-api
)
reject resolve_run "$work/resolved-unknown.json" unknown-app
reject resolve_run "$work/resolved-empty.json" merchant-api ""
reject resolve_run "$work/resolved-duplicate.json" merchant-api merchant-api
reject resolve_run "$work/resolved-combined.json" $'merchant-api\nmerchant-web'

# The protected Dev environment supplies the approve/reject prompt.
review_release() (
  export PATH="$work/ghbin:$PATH" RESOLVE_TEST_WORK="$work"
  export GITHUB_STEP_SUMMARY="$work/review-summary" GITHUB_OUTPUT="$work/review-output"
  export GITHUB_SERVER_URL=https://github.com RELEASE_APPS="$2"
  : >"$GITHUB_STEP_SUMMARY"
  : >"$GITHUB_OUTPUT"
  bash "$scripts/review-dev-release.sh" "$1"
)
for rules in '[]' '[{"type":"wait_timer"}]' '[{"type":"required_reviewers","reviewers":[]}]'; do
  jq -n --argjson rules "$rules" '{protection_rules: $rules}' >"$work/environment.json"
  reject review_release "$work/resolved-all.json" "merchant-api licensing-api"
done
printf '%s\n' '{"protection_rules":[{"type":"required_reviewers","reviewers":[{"type":"User"}]}]}' >"$work/environment.json"
review_release "$work/resolved-all.json" "merchant-api merchant-web hsn-finder licensing-api provider-console" >"$work/warning"
grep -q '^::warning::' "$work/warning"
grep -Fq "$other_commit...$GITHUB_SHA" "$work/review-summary"
grep -Fq 'Build 200' "$work/review-summary"
grep -Fq 'Build 100' "$work/review-summary"
grep -Fq 'Confirm Dev release' "$work/review-output"

review_release "$work/resolved-merchant.json" "merchant-api merchant-web" >"$work/no-warning"
[[ ! -s "$work/no-warning" ]]
grep -Fq 'Build 200' "$work/review-summary"
grep -Fxq 'name=Deploy apps to Dev' "$work/review-output"

mkdir "$work/bin"
export RELEASE_TEST_WORK="$work"
cat >"$work/bin/az" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
operation="$2"
[[ "$operation" != job && "$operation" != revision ]] || operation+=" $3"
while (($# > 0)); do
  case "$1" in
    --name) name="$2"; shift ;;
    --query) query="$2"; shift ;;
    --image) image="$2"; shift ;;
    --yaml) template="$2"; shift ;;
  esac
  shift
done
case "$operation" in
  "job show") printf '{"containers":[{"name":"migrate","env":[{"name":"auth","value":"kept"}]}]}\n' ;;
  "job start")
    jq -e '.containers[0] | .env[0].value == "kept" and .command == ["/app/apply-dev-migration.sh"]
      and (.image | contains("@sha256:"))' "$template" >/dev/null
    printf 'start %s\n' "$name" >>"$RELEASE_TEST_WORK/events"
    printf '%s-execution\n' "$name"
    ;;
  "job execution")
    printf 'complete %s\n' "$name" >>"$RELEASE_TEST_WORK/events"
    printf '%s\n' "${EXECUTION_STATUS:-Succeeded}"
    ;;
  show)
    if [[ "$query" == properties.configuration.ingress.fqdn ]]; then
      printf '%s.example.test\n' "$name"
    else
      printf 'previous\n'
    fi
    ;;
  update)
    printf '%s' "$image" >"$RELEASE_TEST_WORK/$name"
    printf 'update %s %s\n' "$name" "$image" >>"$RELEASE_TEST_WORK/events"
    ;;
  "revision list")
    if [[ "$query" == '[?properties.active].properties.template.containers[0].image' ]]; then
      if [[ "$name" == intelibill-dev-api ]]; then
        case "${ROLLBACK_STATE:-ready}" in
          missing) printf '[]\n'; exit ;;
          starting)
            if [[ ! -f "$RELEASE_TEST_WORK/rollback-started" ]]; then
              touch "$RELEASE_TEST_WORK/rollback-started"
              printf '[]\n'
              exit
            fi
            ;;
        esac
      fi
      printf '["previous"]\n'
      exit
    fi
    image="$(cat "$RELEASE_TEST_WORK/$name")"
    jq -n --arg image "$image" '[{name:"revision",health:"Healthy",running:"Running",image:$image}]'
    ;;
  *) exit 97 ;;
esac
SH
cat >"$work/bin/curl" <<'SH'
#!/usr/bin/env bash
case "${!#}" in
  */api/admin/auth/bootstrap/context) printf '{"available":false,"canResume":false}' ;;
  */api/ping) printf '%s' "${SMOKE_STATUS:-200}" ;;
  */) printf 200 ;;
  *) exit 98 ;;
esac
SH
chmod +x "$work/bin/"*
export PATH="$work/bin:$PATH" RESOURCE_GROUP=test GITHUB_STEP_SUMMARY="$work/summary" MAX_POLLS=1 POLL_INTERVAL_SECONDS=0
deploy="$scripts/deploy-dev-release.sh"

export IMAGES="$both"
ROLLBACK_STATE=starting bash "$deploy" >/dev/null
sed -E 's/ ghcr.io\/[^ ]+//' "$work/events" >"$work/order"
cat >"$work/expected" <<'TXT'
start intelibill-dev-licensing-migrate
complete intelibill-dev-licensing-migrate
start intelibill-dev-migrate
complete intelibill-dev-migrate
update intelibill-dev-licensing-api
update intelibill-dev-hsn-finder
update intelibill-dev-api
update intelibill-dev-licensing-web
update intelibill-dev-web
TXT
diff -u "$work/expected" "$work/order"

: >"$work/events"
ROLLBACK_STATE=missing reject bash "$deploy"
[[ ! -s "$work/events" ]]

: >"$work/events"
EXECUTION_STATUS=Failed reject bash "$deploy"
[[ "$(wc -l <"$work/events" | tr -d ' ')" == 2 ]]

: >"$work/events"
export IMAGES="$merchant"
SMOKE_STATUS=503 reject bash "$deploy"
[[ "$(tail -n 3 "$work/events")" == $'update intelibill-dev-web previous\nupdate intelibill-dev-api previous\nupdate intelibill-dev-hsn-finder previous' ]]
if grep -q licensing "$work/events"; then
  printf 'Merchant-only release touched Licensing.\n' >&2
  exit 1
fi

# A single app updates only itself; the merchant web app still gets the end-to-end check.
: >"$work/events"
export IMAGES="$(bash "$manifest" select "$work/release.json" 2 hsn-finder)"
bash "$deploy" >/dev/null
[[ "$(cat "$work/events")" == "update intelibill-dev-hsn-finder ghcr.io/$GITHUB_REPOSITORY/hsn-finder@sha256:$digest" ]]

: >"$work/events"
export IMAGES="$(bash "$manifest" select "$work/release.json" 2 merchant-web)"
SMOKE_STATUS=503 reject bash "$deploy"
[[ "$(sed -E 's/ ghcr.io\/[^ ]+//' "$work/events")" == $'update intelibill-dev-web\nupdate intelibill-dev-web previous' ]]

printf 'Dev release manifest, rollout order and rollback passed.\n'
