#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
guard="$script_dir/../guard-dev-live-settings.sh"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
export PATH="$work:$PATH"
export MOCK_LIVE_SETTINGS="$work/observed.json"
export MOCK_STOP_ENABLED=false

cat >"$work/az" <<'MOCK'
#!/usr/bin/env bash
set -euo pipefail
case "$1 $2" in
  'containerapp show') cat "$MOCK_LIVE_SETTINGS" ;;
  'rest --method') printf '%s\n' "$MOCK_STOP_ENABLED" ;;
  *) exit 1 ;;
esac
MOCK
chmod +x "$work/az"
cat >"$MOCK_LIVE_SETTINGS" <<'JSON'
{
  "env": [
    {"name": "AdminMail__Port", "value": "587"},
    {"name": "AdminMail__Password", "secretRef": "admin-mail-pass"}
  ],
  "secrets": [
    {"name": "admin-mail-pass", "keyVaultUrl": "https://example.vault.azure.net/secrets/smtp", "identity": "/resourcegroups/dev"}
  ]
}
JSON
cat >"$work/preserved.json" <<'JSON'
[
  {
    "type": "azurerm_container_app",
    "change": {
      "before": {"name": "intelibill-dev-licensing-api"},
      "after": {
        "template": [{"container": [{"env": [
          {"name": "AdminMail__Port", "value": "587"},
          {"name": "AdminMail__Password", "secret_name": "admin-mail-pass"}
        ]}]}],
        "secret": [{"name": "admin-mail-pass", "key_vault_secret_id": "https://example.vault.azure.net/secrets/smtp",
                    "identity": "/resourceGroups/dev"}]
      }
    }
  }
]
JSON
expect_refused() {
  local plan="$1" message="$2"
  if bash "$guard" "$plan" intelibill-dev >"$work/result" 2>&1; then
    printf 'Expected fixture %s to be refused\n' "$plan" >&2
    exit 1
  fi
  grep -Fq "$message" "$work/result"
}

bash "$guard" "$work/preserved.json" intelibill-dev
jq '.[0].change.after.secret=[]' "$work/preserved.json" >"$work/missing-secret.json"
expect_refused "$work/missing-secret.json" 'would change live mail settings'
jq '.[0].change.after.template[0].container[0].env[0].value="465"' "$work/preserved.json" >"$work/port.json"
expect_refused "$work/port.json" 'would change live mail settings'
jq 'del(.[0].change.after)' "$work/preserved.json" >"$work/deleted.json"
expect_refused "$work/deleted.json" 'would change live mail settings'
jq '.env = [{name: "Identity__OutboxKey", secretRef: "identity-outbox-key"}] |
  .secrets[0].name = "identity-outbox-key"' "$MOCK_LIVE_SETTINGS" >"$work/live-outbox.json"
jq '.[0].change.before.name = "intelibill-dev-api"' "$work/preserved.json" >"$work/missing-outbox.json"
MOCK_LIVE_SETTINGS="$work/live-outbox.json" expect_refused "$work/missing-outbox.json" 'would change live mail settings'
printf '%s\n' '[{"type":"azurerm_automation_schedule","change":{"before":{"name":"postgres-stop-2000-utc","id":"/schedule"}}}]' >"$work/schedule.json"
expect_refused "$work/schedule.json" 'would change the paused Dev PostgreSQL stop schedule'
MOCK_STOP_ENABLED=true bash "$guard" "$work/schedule.json" intelibill-dev
printf '%s\n' 'Dev live settings guard passed.'
