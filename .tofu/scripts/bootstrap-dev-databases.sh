#!/usr/bin/env bash
set -euo pipefail
umask 077
sql="$(mktemp)"
trap 'rm -f -- "$sql"' EXIT
printf '%s' "${BOOTSTRAP_SQL_GZIP:?}" | base64 -d | gzip -d >"$sql"

export PGDATABASE=postgres PGSSLMODE=verify-full PGCONNECT_TIMEOUT=5
# The administrator connects to schemas owned by less privileged service roles.
export PGOPTIONS='-c search_path=pg_catalog,pg_temp'
export PGSSLROOTCERT=/etc/ssl/certs/ca-certificates.crt
# The first execution may race Entra administrator or firewall propagation.
for ((attempt = 1; attempt <= 20; attempt++)); do
  if token="$(curl --silent --show-error --fail --max-time 5 --get \
    --header "X-IDENTITY-HEADER: ${IDENTITY_HEADER:?}" \
    --data-urlencode resource=https://ossrdbms-aad.database.windows.net \
    --data-urlencode api-version=2019-08-01 "${IDENTITY_ENDPOINT:?}" |
    jq -er '.access_token | select(type == "string" and length > 0)')" &&
    PGPASSWORD="$token" psql -X -w -Atqc 'SELECT 1' >/dev/null; then
    PGPASSWORD="$token" psql -X -w -v ON_ERROR_STOP=1 \
      -v app_dev_oid="${APP_DEV_OID:?}" -v mig_dev_oid="${MIG_DEV_OID:?}" \
      -v lic_app_dev_oid="${LIC_APP_DEV_OID:?}" -v lic_mig_dev_oid="${LIC_MIG_DEV_OID:?}" -f "$sql"
    exit 0
  fi
  sleep 5
done
printf 'Could not connect to Dev PostgreSQL as the bootstrap administrator.\n' >&2
exit 1
