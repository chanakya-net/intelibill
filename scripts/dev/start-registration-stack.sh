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

if [[ ! -f "$REGISTRATION_LOCAL_DIR/server.pfx" ]]; then
  staging="$(mktemp -d "$REGISTRATION_LOCAL_DIR/keys.XXXXXX")"
  trap cleanup_staging EXIT
  openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj '/CN=Intelibill local registration CA' \
    -keyout "$staging/ca.key" -out "$staging/ca.crt" >/dev/null 2>&1
  openssl req -new -newkey rsa:2048 -nodes -subj '/CN=licensing-api' \
    -keyout "$staging/server.key" -out "$staging/server.csr" >/dev/null 2>&1
  printf '%s\n' 'subjectAltName=DNS:licensing-api' 'extendedKeyUsage=serverAuth' > "$staging/server.ext"
  openssl x509 -req -days 365 -in "$staging/server.csr" -CA "$staging/ca.crt" -CAkey "$staging/ca.key" \
    -CAcreateserial -extfile "$staging/server.ext" -out "$staging/server.crt" >/dev/null 2>&1
  openssl rand -hex 24 > "$staging/pfx-password"
  openssl pkcs12 -export -inkey "$staging/server.key" -in "$staging/server.crt" \
    -passout "file:$staging/pfx-password" -out "$staging/server.pfx"
  # Readable by the non-root container process. The containing directory is private to this OS user.
  chmod 644 "$staging/ca.crt" "$staging/server.pfx"
  mv "$staging/ca.crt" "$staging/pfx-password" "$REGISTRATION_LOCAL_DIR/"
  mv "$staging/server.pfx" "$REGISTRATION_LOCAL_DIR/"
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
export REGISTRATION_CA_HASH REGISTRATION_PFX_PASSWORD \
  REGISTRATION_MERCHANT_PEM REGISTRATION_MERCHANT_PUBLIC \
  REGISTRATION_BILLING_DELEGATION_PEM REGISTRATION_BILLING_DELEGATION_PUBLIC \
  REGISTRATION_SHOP_AFFILIATION_PEM REGISTRATION_SHOP_AFFILIATION_PUBLIC \
  REGISTRATION_SHOP_TRIAL_PEM REGISTRATION_SHOP_TRIAL_PUBLIC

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

REGISTRATION_MFA_KEY="${INTELIBILL_ADMIN_MFA_LOCAL_KEY:-$(read_local_key mfa-key)}"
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
  1. The $REGISTRATION_LOCAL_DIR directory or $REGISTRATION_LOCAL_DIR/mfa-key was regenerated or edited.
  2. You are running against an existing database volume from another checkout.
  3. An exported INTELIBILL_ADMIN_MFA_LOCAL_KEY environment variable is overriding $REGISTRATION_LOCAL_DIR/mfa-key.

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

case "${1:-up}" in
  down|--down|stop|rm|ps|logs)
    ;;
  *)
    check_mfa_key_fingerprint
    ;;
esac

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
