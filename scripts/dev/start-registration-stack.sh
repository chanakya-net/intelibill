#!/usr/bin/env bash
# Start the full local stack with ephemeral-development trust for merchant-licensing channels.
set -euo pipefail
umask 077
cd "$(git rev-parse --show-toplevel)"
export REGISTRATION_LOCAL_DIR="${REGISTRATION_LOCAL_DIR:-$PWD/.env.registration}"
mkdir -p "$REGISTRATION_LOCAL_DIR"

staging=""
cleanup_staging() {
  if [[ -n "$staging" ]]; then
    rm -rf "$staging"
  fi
}

if [[ ! -f "$REGISTRATION_LOCAL_DIR/server.pfx" || ! -f "$REGISTRATION_LOCAL_DIR/backend.pfx" \
  || ! -f "$REGISTRATION_LOCAL_DIR/ca.crt" || ! -f "$REGISTRATION_LOCAL_DIR/pfx-password" ]]; then
  staging="$(mktemp -d "$REGISTRATION_LOCAL_DIR/keys.XXXXXX")"
  trap cleanup_staging EXIT
  openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj '/CN=Intelibill local registration CA' \
    -keyout "$staging/ca.key" -out "$staging/ca.crt" >/dev/null 2>&1
  openssl rand -hex 24 > "$staging/pfx-password"
  issue_server_pfx() {
    local host="$1"
    local pfx_name="$2"
    openssl req -new -newkey rsa:2048 -nodes -subj "/CN=$host" \
      -keyout "$staging/$host.key" -out "$staging/$host.csr" >/dev/null 2>&1
    printf '%s\n' "subjectAltName=DNS:$host" 'extendedKeyUsage=serverAuth' > "$staging/$host.ext"
    openssl x509 -req -days 365 -in "$staging/$host.csr" -CA "$staging/ca.crt" -CAkey "$staging/ca.key" \
      -CAcreateserial -CAserial "$staging/ca.srl" -extfile "$staging/$host.ext" \
      -out "$staging/$host.crt" >/dev/null 2>&1
    openssl pkcs12 -export -inkey "$staging/$host.key" -in "$staging/$host.crt" \
      -passout "file:$staging/pfx-password" -out "$staging/$pfx_name"
  }
  issue_server_pfx licensing-api server.pfx
  issue_server_pfx backend backend.pfx
  # Readable by the non-root container processes. The containing directory is private to this OS user.
  chmod 644 "$staging/ca.crt" "$staging/server.pfx" "$staging/backend.pfx"
  mv "$staging/ca.crt" "$staging/pfx-password" "$REGISTRATION_LOCAL_DIR/"
  mv "$staging/server.pfx" "$staging/backend.pfx" "$REGISTRATION_LOCAL_DIR/"
  # Remove staging explicitly because exec below replaces the shell without firing the EXIT trap.
  rm -rf "$staging"
  staging=""
  trap - EXIT
fi

# Generate each channel's RSA keypair independently so existing checkouts with server.pfx pick up new
# channels without regenerating TLS trust, and strict key-separation checks see distinct keys per channel.
ensure_rsa_keypair() {
  local name="$1"
  local pem_path="$REGISTRATION_LOCAL_DIR/$name.pem"
  local pub_path="$REGISTRATION_LOCAL_DIR/$name.pub"
  if [[ -f "$pem_path" && -f "$pub_path" ]]; then
    return 0
  fi
  staging="$(mktemp -d "$REGISTRATION_LOCAL_DIR/keypair.XXXXXX")"
  trap cleanup_staging EXIT
  openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out "$staging/$name.pem" 2>/dev/null
  openssl pkey -in "$staging/$name.pem" -pubout -out "$staging/$name.pub"
  mv "$staging/$name.pem" "$staging/$name.pub" "$REGISTRATION_LOCAL_DIR/"
  rm -rf "$staging"
  staging=""
  trap - EXIT
}

ensure_rsa_keypair merchant
ensure_rsa_keypair billing-delegation
ensure_rsa_keypair shop-affiliation
ensure_rsa_keypair shop-trial
ensure_rsa_keypair licensing-entitlement

REGISTRATION_CA_HASH="$(openssl x509 -hash -noout -in "$REGISTRATION_LOCAL_DIR/ca.crt")"
REGISTRATION_PFX_PASSWORD="$(cat "$REGISTRATION_LOCAL_DIR/pfx-password")"
REGISTRATION_MERCHANT_PEM="$(cat "$REGISTRATION_LOCAL_DIR/merchant.pem")"
REGISTRATION_MERCHANT_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/merchant.pub")"
REGISTRATION_BILLING_DELEGATION_PEM="$(cat "$REGISTRATION_LOCAL_DIR/billing-delegation.pem")"
REGISTRATION_BILLING_DELEGATION_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/billing-delegation.pub")"
REGISTRATION_SHOP_AFFILIATION_PEM="$(cat "$REGISTRATION_LOCAL_DIR/shop-affiliation.pem")"
REGISTRATION_SHOP_AFFILIATION_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/shop-affiliation.pub")"
REGISTRATION_SHOP_TRIAL_PEM="$(cat "$REGISTRATION_LOCAL_DIR/shop-trial.pem")"
REGISTRATION_SHOP_TRIAL_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/shop-trial.pub")"
REGISTRATION_LICENSING_ENTITLEMENT_PEM="$(cat "$REGISTRATION_LOCAL_DIR/licensing-entitlement.pem")"
REGISTRATION_LICENSING_ENTITLEMENT_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/licensing-entitlement.pub")"
export REGISTRATION_CA_HASH REGISTRATION_PFX_PASSWORD \
  REGISTRATION_MERCHANT_PEM REGISTRATION_MERCHANT_PUBLIC \
  REGISTRATION_BILLING_DELEGATION_PEM REGISTRATION_BILLING_DELEGATION_PUBLIC \
  REGISTRATION_SHOP_AFFILIATION_PEM REGISTRATION_SHOP_AFFILIATION_PUBLIC \
  REGISTRATION_SHOP_TRIAL_PEM REGISTRATION_SHOP_TRIAL_PUBLIC \
  REGISTRATION_LICENSING_ENTITLEMENT_PEM REGISTRATION_LICENSING_ENTITLEMENT_PUBLIC

# Keep enrollment and session keys independent and stable when the two services restart.
read_local_key() {
  local key_path="$REGISTRATION_LOCAL_DIR/$1"
  local temporary
  if [[ ! -f "$key_path" ]]; then
    temporary="$(mktemp "$REGISTRATION_LOCAL_DIR/key.XXXXXX")"
    openssl rand -base64 32 > "$temporary"
    ln "$temporary" "$key_path" 2>/dev/null || [[ -f "$key_path" ]]
    rm -f "$temporary"
  fi
  cat "$key_path"
}

# Commands that start nothing (down, logs, ...) must leave the MFA key alone: a key created by one of them
# would let the next start skip the refusal below.
starts_services=1
case "${1:-up}" in
  down|--down|stop|rm|ps|logs|config)
    starts_services=0
    ;;
esac

# Compose derives the project name from the directory the same way: lower case, [a-z0-9_-] only, and no
# leading separator.
compose_project_name() {
  if [[ -n "${COMPOSE_PROJECT_NAME:-}" ]]; then
    printf '%s' "$COMPOSE_PROJECT_NAME"
    return 0
  fi
  basename "$PWD" | tr '[:upper:]' '[:lower:]' | tr -cd 'a-z0-9_-' | sed 's/^[_-]*//'
}

# A key generated now cannot read what an earlier key encrypted. The fingerprint below lives beside the key, so
# it cannot notice both being deleted together; the database volume outliving them is the sign of that.
refuse_new_mfa_key_over_existing_database() {
  if [[ -n "${INTELIBILL_ADMIN_MFA_LOCAL_KEY:-}" || -f "$REGISTRATION_LOCAL_DIR/mfa-key" ]]; then
    return 0
  fi
  if [[ "${INTELIBILL_ACCEPT_NEW_MFA_KEY:-}" == 1 ]]; then
    return 0
  fi
  local volume
  volume="$(compose_project_name)_postgres_data"
  if ! docker volume inspect "$volume" >/dev/null 2>&1; then
    return 0
  fi
  cat >&2 <<EOF
Error: $REGISTRATION_LOCAL_DIR/mfa-key is missing, but the database volume $volume already exists.
Generating a new admin MFA key would leave the administrator TOTP secrets and recovery codes in that database
unreadable (503 Mfa.KeyUnavailable).

To continue:
  - Restore the earlier key to $REGISTRATION_LOCAL_DIR/mfa-key, or export it as INTELIBILL_ADMIN_MFA_LOCAL_KEY.
  - Or, if no administrator has enrolled MFA in that database yet, accept a new key:
      INTELIBILL_ACCEPT_NEW_MFA_KEY=1 scripts/dev/start-registration-stack.sh
  - Or reset the local database volume for a clean start:
      scripts/dev/start-registration-stack.sh down -v
EOF
  exit 1
}

# A fingerprint whose key file is gone describes nothing, and would refuse the key generated next.
discard_fingerprint_of_missing_mfa_key() {
  if [[ -z "${INTELIBILL_ADMIN_MFA_LOCAL_KEY:-}" && ! -f "$REGISTRATION_LOCAL_DIR/mfa-key" ]]; then
    rm -f "$REGISTRATION_LOCAL_DIR/mfa-key.fingerprint"
  fi
}

# Compose needs a value to read its files, but a command that starts nothing never uses it.
existing_mfa_key_or_placeholder() {
  if [[ -f "$REGISTRATION_LOCAL_DIR/mfa-key" ]]; then
    cat "$REGISTRATION_LOCAL_DIR/mfa-key"
    return 0
  fi
  printf '%s' 'unused-by-commands-that-start-nothing'
}

if [[ "$starts_services" == 1 ]]; then
  refuse_new_mfa_key_over_existing_database
  discard_fingerprint_of_missing_mfa_key
  REGISTRATION_MFA_KEY="${INTELIBILL_ADMIN_MFA_LOCAL_KEY:-$(read_local_key mfa-key)}"
else
  REGISTRATION_MFA_KEY="${INTELIBILL_ADMIN_MFA_LOCAL_KEY:-$(existing_mfa_key_or_placeholder)}"
fi
REGISTRATION_SESSION_KEY="${INTELIBILL_ADMIN_SESSION_SIGNING_KEY:-$(read_local_key session-key)}"
export REGISTRATION_MFA_KEY REGISTRATION_SESSION_KEY

check_mfa_key_fingerprint() {
  local fingerprint_path="$REGISTRATION_LOCAL_DIR/mfa-key.fingerprint"
  local current_fingerprint
  current_fingerprint="$(printf '%s' "$REGISTRATION_MFA_KEY" | openssl dgst -sha256 -hex | awk '{print $NF}' | cut -c1-16)"
  if [[ -f "$fingerprint_path" ]]; then
    local recorded_fingerprint
    recorded_fingerprint="$(tr -d '[:space:]' < "$fingerprint_path")"
    if [[ "$recorded_fingerprint" != "$current_fingerprint" ]]; then
      cat >&2 <<EOF
Error: Admin MFA key fingerprint mismatch (recorded: $recorded_fingerprint, current: $current_fingerprint).
Starting licensing-api with a different MFA root key breaks existing administrator TOTP and recovery codes
(503 Mfa.KeyUnavailable).

Common causes:
  1. $REGISTRATION_LOCAL_DIR/mfa-key was edited or replaced on its own.
  2. An exported INTELIBILL_ADMIN_MFA_LOCAL_KEY environment variable is overriding $REGISTRATION_LOCAL_DIR/mfa-key,
     or was set on earlier runs and is not set now.

To recover:
  - Unset INTELIBILL_ADMIN_MFA_LOCAL_KEY if it is overriding $REGISTRATION_LOCAL_DIR/mfa-key unexpectedly.
  - Restore the matching mfa-key to $REGISTRATION_LOCAL_DIR/mfa-key if you have a backup for this database.
  - Or reset the local database volume and remove the fingerprint file for a clean start:
      scripts/dev/start-registration-stack.sh down -v
      rm -f "$fingerprint_path"
EOF
      exit 1
    fi
    return 0
  fi
  local temporary
  temporary="$(mktemp "$REGISTRATION_LOCAL_DIR/fingerprint.XXXXXX")"
  printf '%s\n' "$current_fingerprint" > "$temporary"
  ln "$temporary" "$fingerprint_path" 2>/dev/null || [[ -f "$fingerprint_path" ]]
  rm -f "$temporary"
}

if [[ "$starts_services" == 1 ]]; then
  check_mfa_key_fingerprint
fi

compose=(docker compose -f docker-compose.yml -f scripts/dev/registration-compose.yml --profile full)
if [[ "${1:-}" == prepare-owner ]]; then
  if [[ "$#" != 3 ]]; then
    echo 'Usage: start-registration-stack.sh prepare-owner VERIFIED_EMAIL VERIFICATION_REFERENCE' >&2
    exit 2
  fi
  exec "${compose[@]}" run -T --rm --no-deps -e DOTNET_ENVIRONMENT=Development \
    -e LicensingMigrationDatabase__Host=postgres -e LicensingMigrationDatabase__Database=intelibill_licensing_dev \
    -e LicensingMigrationDatabase__Username=intelibill_licensing_migrator \
    -e LicensingMigrationDatabase__Password=intelibill_licensing_migrator_password \
    licensing-api bootstrap-admin prepare --verified-email "$2" --verification-reference "$3" \
    --admin-origin "http://localhost:${INTELIBILL_ADMIN_WEB_PORT:-4001}"
fi
if [[ "$#" == 0 ]]; then
  set -- up --build -d
fi
exec "${compose[@]}" "$@"
