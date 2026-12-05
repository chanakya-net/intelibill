#!/usr/bin/env bash
# Return only missing databases already tracked by the Dev plan. OpenTofu handles first-time creates.
set -euo pipefail
plan_json="${1:?Expected rendered Dev plan}"
live="$(az postgres flexible-server db list --resource-group "${TF_VAR_resource_group_name:?}" \
  --server-name "${TF_VAR_postgres_server_name:?}" --query '[].name' -o json)"
jq -ecS --argjson live "$live" '
  if ($live | type != "array" or any(.[]; type != "string") or index("postgres") == null)
    then error("Incomplete Dev database inventory") else . end |
  [.resource_changes[] | select(.module_address == "module.database" and
    .type == "azurerm_postgresql_flexible_server_database" and .name == "app") | .change] |
  if (map(.after.name) | sort) != ["intelibill_dev", "intelibill_licensing_dev"] or
    any(.[]; .before != null and (.before.name != .after.name or
      ([.before.charset, .before.collation] | any(.[]; type != "string" or length == 0))))
    then error("Unexpected Dev database plan") else . end |
  [.[] | select(.before != null) | .before | {name, charset, collation} |
    select(.name as $db | $live | index($db) == null)] | sort_by(.name)
' "$plan_json"
