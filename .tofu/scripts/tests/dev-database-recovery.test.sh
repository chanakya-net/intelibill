#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
export PATH="$work:$PATH" TF_VAR_resource_group_name=dev TF_VAR_postgres_server_name=dev-server
cat >"$work/az" <<'MOCK'
#!/usr/bin/env bash
set -eu
[[ "$*" == "postgres flexible-server db list --resource-group dev --server-name dev-server --query [].name -o json" ]]
printf '%s' "${LIVE_DATABASES:?}"
MOCK
chmod +x "$work/az"
jq -n '{resource_changes: (["intelibill_dev", "intelibill_licensing_dev"] | map(
  {name: ., charset:"utf8", collation:"en_US.utf8"} as $db |
  {module_address:"module.database", type:"azurerm_postgresql_flexible_server_database", name:"app",
   change:{before:$db, after:$db}}))}' >"$work/plan"
check() {
  LIVE_DATABASES="$1" bash "$root/dev-database-recovery.sh" "$work/plan" |
    jq -e --argjson expected "$2" 'map(.name) == $expected and all(.[]; .charset=="utf8" and .collation=="en_US.utf8")' >/dev/null
}
check '["postgres","intelibill_dev","intelibill_licensing_dev"]' '[]'
check '["postgres","intelibill_dev"]' '["intelibill_licensing_dev"]'
check '["postgres"]' '["intelibill_dev","intelibill_licensing_dev"]'
if check '[]' '[]' 2>/dev/null; then
  exit 1
fi
jq '.resource_changes[0].change.before=null' "$work/plan" >"$work/new"
mv "$work/new" "$work/plan"
check '["postgres"]' '["intelibill_licensing_dev"]'
printf 'Dev missing database detection passed.\n'

# Exercise the real approval digest and restore loop with cloud commands recorded locally.
mkdir -p "$work/tofu-root/scripts" "$work/tofu-root/envs/dev"
cp "$root"/{dev-infrastructure,dev-database-recovery}.sh "$work/tofu-root/scripts/"
for guard in guard-dev-live-settings guard-dev-egress-plan; do
  printf '#!/bin/sh\nexit 0\n' >"$work/tofu-root/scripts/$guard.sh"
done
cat >"$work/tofu-root/scripts/check-container-app-egress.sh" <<'MOCK'
#!/usr/bin/env bash
printf '{"dev":["192.0.2.1"]}\n'
MOCK
chmod +x "$work/tofu-root/scripts/"*.sh
export MOCK_PLAN="$work/plan" CALLS="$work/calls"
jq '.resource_changes[] |= (.mode="managed" | .change.actions=["no-op"] | .change.before=.change.after)' "$work/plan" >"$work/managed"
mv "$work/managed" "$MOCK_PLAN"
cat >"$work/tofu" <<'MOCK'
#!/usr/bin/env bash
set -eu
case "$2" in
  init|plan) exit 0 ;;
  show) cat "$MOCK_PLAN" ;;
  *) exit 2 ;;
esac
MOCK
cat >"$work/az" <<'MOCK'
#!/usr/bin/env bash
set -eu
case "$*" in
  'account show --query id -o tsv') printf '%s' "$TF_VAR_subscription_id" ;;
  'postgres flexible-server db list '*) printf '%s' "$LIVE_DATABASES" ;;
  'postgres flexible-server db create '*) printf '%s\n' "$*" >>"$CALLS" ;;
  *) exit 2 ;;
esac
MOCK
chmod +x "$work/tofu" "$work/az"
export STATE_ACCOUNT=state TF_VAR_subscription_id=sub TF_VAR_key_vault_name=vault
export TF_VAR_admin_object_id=operator TF_VAR_admin_principal_name=operator TF_VAR_secret_officer_object_ids='[]'
export GITHUB_OUTPUT="$work/output" GITHUB_STEP_SUMMARY="$work/summary" LIVE_DATABASES='["postgres","intelibill_dev"]'
infra="$work/tofu-root/scripts/dev-infrastructure.sh"
bash "$infra" plan
[[ ! -e "$CALLS" ]]
REVIEWED_PLAN_DIGEST="$(sed -n 's/^digest=//p' "$GITHUB_OUTPUT")"
export REVIEWED_PLAN_DIGEST
if LIVE_DATABASES='["postgres"]' bash "$infra" apply 2>/dev/null; then
  exit 1
fi
[[ ! -e "$CALLS" ]]
bash "$infra" apply
expected='postgres flexible-server db create --resource-group dev --server-name dev-server'
expected+=' --name intelibill_licensing_dev --charset utf8 --collation en_US.utf8 --only-show-errors -o none'
[[ "$(cat "$CALLS")" == "$expected" ]]
printf 'Only the reviewed missing database was recreated.\n'
