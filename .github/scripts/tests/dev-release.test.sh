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

# The protected Dev environment supplies the approve/reject prompt.
review_commit() (
  export GITHUB_STEP_SUMMARY="$work/review-summary" GITHUB_OUTPUT="$work/review-output"
  export GITHUB_SERVER_URL=https://github.com IMAGES_RUN_ID=123 RELEASE_APPS=merchant-api
  export PUBLISH_COMMIT="$other_commit"
  gh() {
    [[ "$*" == "api repos/$GITHUB_REPOSITORY/environments/dev" ]] || return 1
    cat "$work/environment.json"
  }
  source "$scripts/review-dev-build-commit.sh"
)
for rules in '[]' '[{"type":"wait_timer"}]' '[{"type":"required_reviewers","reviewers":[]}]'; do
  jq -n --argjson rules "$rules" '{protection_rules: $rules}' >"$work/environment.json"
  reject review_commit
done
printf '%s\n' '{"protection_rules":[{"type":"required_reviewers","reviewers":[{"type":"User"}]}]}' >"$work/environment.json"
review_commit >"$work/warning"
grep -q '^::warning::' "$work/warning"
grep -Fq "$other_commit...$GITHUB_SHA" "$work/review-summary"
grep -Fq 'Confirm Build 123' "$work/review-output"

digest="$(printf '%064d' 1)"
image_files=()
for image in api web migrate hsn-finder licensing-api licensing-web licensing-migrate; do
  image_files+=("$work/$image.json")
  jq -n --arg key "$image" --arg ref "ghcr.io/$GITHUB_REPOSITORY/$image@sha256:$digest" \
    '{($key): $ref}' >"$work/$image.json"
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
done
bash "$manifest" write "$work/merchant.json" "${image_files[@]:0:4}"
[[ "$(bash "$manifest" select "$work/merchant.json" 2 merchant-api merchant-web hsn-finder)" == "$merchant" ]]
reject bash "$manifest" select "$work/merchant.json" 2 provider-console
reject bash "$manifest" select "$work/merchant.json" 2 hsn-finder licensing-api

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
