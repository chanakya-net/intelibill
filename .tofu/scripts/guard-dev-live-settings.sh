#!/usr/bin/env bash
set -euo pipefail

changes="${1:?Expected managed resource changes JSON}"
group="${2:?Expected Dev resource group}"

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
