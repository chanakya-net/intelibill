#!/usr/bin/env bash
set -euo pipefail

changes="${1:?Expected managed resource changes JSON}"
group="${2:?Expected Dev resource group}"

guard_images() {
  local name="$1" live
  if ! live="$(az containerapp show --resource-group "$group" --name "$name" --output json --only-show-errors \
    --query '{latest:properties.latestRevisionName,ready:properties.latestReadyRevisionName,
      containers:properties.template.containers[].{name:name,image:image}}' 2>/dev/null)" ||
    ! jq -e '(.latest | type=="string" and length>0) and
      (.containers | type=="array" and length>0 and all(.[];
        (.name | type=="string" and length>0) and (.image | type=="string" and length>0)))' <<<"$live" >/dev/null 2>&1; then
    printf 'Could not verify live container images on %s.\n' "$name" >&2
    exit 1
  fi
  if ! jq -e '.latest==.ready' <<<"$live" >/dev/null; then
    printf 'The latest revision on %s is not ready. Start a new infrastructure review when the app is ready.\n' "$name" >&2
    exit 1
  fi
  jq -en --argjson live "$live" --arg name "$name" --slurpfile changes "$changes" '
    first($changes[0][] | select(.type=="azurerm_container_app" and .change.before.name==$name)).change.after as $after |
    [$after.template[]?.container[]?] as $planned |
    all($live.containers[]; . as $current | any($planned[]; .name==$current.name and .image==$current.image))
  ' >/dev/null || {
    printf 'The plan would change a live container image on %s. Review a refreshed plan before applying.\n' "$name" >&2
    exit 1
  }
}

existing_apps="$(jq -r '
  .[] | select(.type=="azurerm_container_app" and .change.before!=null) | .change.before.name |
  if type=="string" and length>0 then . else error("Container App change is missing a name") end
' "$changes")"
if [[ -n "$existing_apps" ]]; then
  while IFS= read -r app; do
    guard_images "$app"
  done <<<"$existing_apps"
fi

new_apps="$(jq -r '
  .[] | select(.type=="azurerm_container_app" and .change.before==null) | .change.after.name |
  if type=="string" and length>0 then . else error("Container App create is missing a name") end
' "$changes")"
if [[ -n "$new_apps" ]]; then
  if ! live_names="$(az containerapp list --resource-group "$group" --output json --only-show-errors \
    --query '[].name' 2>/dev/null)" ||
    ! jq -es 'length==1 and (.[0] | type=="array" and all(.[]; type=="string" and length>0))' \
      <<<"$live_names" >/dev/null 2>&1; then
    printf 'Could not verify new Container App names against Azure.\n' >&2
    exit 1
  fi
  while IFS= read -r app; do
    if ! jq -e --arg name "$app" 'all(.[]; ascii_downcase != ($name | ascii_downcase))' <<<"$live_names" >/dev/null; then
      printf 'The plan would create %s, but it already exists in Azure. Start a new infrastructure review.\n' "$app" >&2
      exit 1
    fi
  done <<<"$new_apps"
fi

guard_mail() {
  local name="$1" pattern="$2" live
  if ! jq -e --arg name "$name" '
    any(.[]; .type=="azurerm_container_app" and .change.before.name == $name)
  ' "$changes" >/dev/null; then
    return
  fi
  live="$(az containerapp show --resource-group "$group" --name "$name" --output json --only-show-errors \
    --query '{env:properties.template.containers[0].env,secrets:properties.configuration.secrets}')"
  jq -en --argjson live "$live" --arg name "$name" --arg pattern "$pattern" --slurpfile changes "$changes" '
    [$changes[0][] | select(.type=="azurerm_container_app" and .change.before.name==$name)][0].change.after as $after |
    [$after.template[]?.container[]?.env[]?] as $planned_env |
    all($live.env[]? | select(.name | test($pattern)); . as $setting |
      any($planned_env[]; .name==$setting.name and
        (.value // "")==($setting.value // "") and (.secret_name // "")==($setting.secretRef // "")) and
      (if $setting.secretRef then
        (first($live.secrets[]? | select(.name==$setting.secretRef)) // {}) as $live_secret |
        any($after.secret[]?; .name==$live_secret.name and
          .key_vault_secret_id==$live_secret.keyVaultUrl and
          (.identity | ascii_downcase)==($live_secret.identity | ascii_downcase))
      else true end)
    )
  ' >/dev/null || {
    printf 'The plan would change live mail settings on %s. Reconcile them before applying.\n' "$name" >&2
    exit 1
  }
}

guard_mail intelibill-dev-api '^(Email__|Identity__OutboxKey$)'
guard_mail intelibill-dev-licensing-api '^AdminMail__'

stop_schedule="$(jq -r '
  first(.[] | select(.type=="azurerm_automation_schedule" and
    .change.before.name=="postgres-stop-2000-utc") | .change.before.id) // ""
' "$changes")"
if [[ -n "$stop_schedule" ]]; then
  enabled="$(az rest --method get --uri "https://management.azure.com$stop_schedule?api-version=2024-10-23" \
    --query properties.isEnabled -o tsv --only-show-errors)"
  if [[ "$enabled" != true ]]; then
    printf 'The plan would change the paused Dev PostgreSQL stop schedule.\n' >&2
    exit 1
  fi
fi
