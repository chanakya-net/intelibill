#!/usr/bin/env bash
set -euo pipefail

# select picks the images of the ticked apps. An API brings its migration image,
# so its migrations run before it starts.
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
    jq -er --arg repo "$GITHUB_REPOSITORY" --arg sha "${DEV_RELEASE_COMMIT:-${GITHUB_SHA:?}}" '
      select(.head_repository.full_name == $repo and .repository.full_name == $repo
        and .head_sha == $sha and .head_branch == "main"
        and (.path == ".github/workflows/build.yml" or .path == ".github/workflows/build.yml@main")
        and (.event == "push" or .event == "workflow_dispatch")
        and .status == "completed" and .conclusion == "success"
        and (.run_attempt | type == "number"))
      | .run_attempt
    ' "$file" || {
      printf 'Use a successful Build run for this commit on main.\n' >&2
      exit 1
    }
    ;;
  select)
    attempt="${3:?Expected publish attempt}"
    (($# > 3)) || {
      printf 'Select at least one app.\n' >&2
      exit 1
    }
    apps="$(printf '%s\n' "${@:4}" | jq -Rsc 'split("\n") | map(select(length > 0))')"
    jq -ec --arg sha "${DEV_RELEASE_COMMIT:-${GITHUB_SHA:?}}" --arg attempt "$attempt" --argjson apps "$apps" --arg prefix "$image_prefix" '
      def merchant: ["api", "web", "migrate", "hsn-finder"];
      def licensing: ["licensing-api", "licensing-web", "licensing-migrate"];
      def known_keys: [merchant, licensing, (merchant + licensing)] | map(sort);
      def app_images: {
        "merchant-api": ["api", "migrate"],
        "merchant-web": ["web"],
        "hsn-finder": ["hsn-finder"],
        "licensing-api": ["licensing-api", "licensing-migrate"],
        "provider-console": ["licensing-web"]
      };
      select(all($apps[]; app_images[.] != null) and ($apps | length) == ($apps | unique | length))
      | ([$apps[] | app_images[.][]]) as $wanted
      | select(.commit == $sha and .attempt == $attempt)
      | .images
      | select(type == "object" and (keys as $keys | any(known_keys[]; . == $keys)))
      | select(all(to_entries[]; .key as $key | .value
          | type == "string" and startswith($prefix + $key + "@")
            and (split("@") | length == 2 and (.[1] | test("^sha256:[a-f0-9]{64}$")))))
      | with_entries(select(.key as $key | $wanted | index($key) != null))
      | select(length == ($wanted | length))
    ' "$file" || {
      printf 'The Build run lacks a ticked app, the app name is unknown, or an image digest is invalid.\n' >&2
      exit 1
    }
    ;;
  *)
    printf 'Unsupported manifest operation: %s\n' "$mode" >&2
    exit 1
    ;;
esac
