#!/usr/bin/env bash
set -euo pipefail

repo_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY"
printf '::warning::Build %s uses %s. This deployment was started on %s. Review the difference before approving Dev.\n' \
  "$IMAGES_RUN_ID" "$PUBLISH_COMMIT" "$GITHUB_SHA"
{
  printf '## Confirm the different build commit\n\n'
  printf 'Selected apps: %s\n\n' "$RELEASE_APPS"
  printf '[Build %s](%s/actions/runs/%s) contains `%s`. This deployment was started on `%s`.\n\n' \
    "$IMAGES_RUN_ID" "$repo_url" "$IMAGES_RUN_ID" "$PUBLISH_COMMIT" "$GITHUB_SHA"
  printf '[Compare the commits](%s/compare/%s...%s).\n\n' "$repo_url" "$PUBLISH_COMMIT" "$GITHUB_SHA"
  printf 'In **Review deployments**, approve **dev** to deploy these images, or reject to stop the release.\n'
} >>"$GITHUB_STEP_SUMMARY"

# GitHub pauses the dev job only when the environment has a required reviewer.
if ! gh api "repos/$GITHUB_REPOSITORY/environments/dev" |
  jq -e 'any(.protection_rules[]?; .type == "required_reviewers" and (.reviewers | length > 0))' >/dev/null; then
  echo 'Configure a required reviewer on the dev environment before deploying a different build commit.' >&2
  exit 1
fi
printf 'name=Confirm Build %s (%s) for Dev (dispatch %s)\n' \
  "$IMAGES_RUN_ID" "${PUBLISH_COMMIT:0:8}" "${GITHUB_SHA:0:8}" >>"$GITHUB_OUTPUT"
