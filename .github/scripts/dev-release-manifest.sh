#!/usr/bin/env bash
set -euo pipefail

mode="${1:?Expected write, verify-run, or select}"
file="${2:?Expected JSON path}"
image_prefix="ghcr.io/${GITHUB_REPOSITORY:?}/"
image_prefix="$(printf '%s' "$image_prefix" | tr '[:upper:]' '[:lower:]')"

case "$mode" in
  write)
    jq -es --arg sha "${GITHUB_SHA:?}" --arg attempt "${GITHUB_RUN_ATTEMPT:?}" '
      {commit: $sha, attempt: $attempt, images: (add // {})}
    ' "${@:3}" >"$file"
    ;;
  verify-run)
    jq -er --arg repo "$GITHUB_REPOSITORY" --arg sha "${GITHUB_SHA:?}" '
      select(.head_repository.full_name == $repo and .repository.full_name == $repo
        and .head_sha == $sha and .head_branch == "main"
        and (.path == ".github/workflows/deploy.yml" or .path == ".github/workflows/deploy.yml@main")
        and (.event == "push" or .event == "workflow_dispatch")
        and .status == "completed" and .conclusion == "success"
        and (.run_attempt | type == "number"))
      | .run_attempt
    ' "$file" || {
      printf 'Use a successful Application Release publish run for this commit on main.\n' >&2
      exit 1
    }
    ;;
  select)
    scope="${3:?Expected release scope}"
    attempt="${4:?Expected publish attempt}"
    jq -ec --arg sha "${GITHUB_SHA:?}" --arg attempt "$attempt" --arg scope "$scope" --arg prefix "$image_prefix" '
      def merchant: ["api", "web", "migrate", "hsn-finder"];
      def licensing: ["licensing-api", "licensing-web", "licensing-migrate"];
      def known_keys: [merchant, licensing, (merchant + licensing)] | map(sort);
      select(.commit == $sha and .attempt == $attempt)
      | .images
      | select(type == "object" and (keys as $keys | any(known_keys[]; . == $keys)))
      | select(all(to_entries[]; .key as $key | .value
          | type == "string" and startswith($prefix + $key + "@")
            and (split("@") | length == 2 and (.[1] | test("^sha256:[a-f0-9]{64}$")))))
      | if $scope == "merchant" then with_entries(select(.key as $key | merchant | index($key) != null))
        elif $scope == "licensing" then with_entries(select(.key as $key | licensing | index($key) != null))
        elif $scope == "both" then .
        else error("Invalid Dev release scope")
        end
      | select(length == (if $scope == "both" then 7 elif $scope == "merchant" then 4 else 3 end))
    ' "$file" || {
      printf 'The manifest lacks the selected stack or has invalid image digests.\n' >&2
      exit 1
    }
    ;;
  *)
    printf 'Unsupported manifest operation: %s\n' "$mode" >&2
    exit 1
    ;;
esac
