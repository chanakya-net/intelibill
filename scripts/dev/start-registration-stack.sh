#!/usr/bin/env bash
# Start the full local stack with ephemeral-development trust for merchant shop registrations.
set -euo pipefail
umask 077
cd "$(git rev-parse --show-toplevel)"
export REGISTRATION_LOCAL_DIR="$PWD/.env.registration"
mkdir -p "$REGISTRATION_LOCAL_DIR"
if [[ ! -f "$REGISTRATION_LOCAL_DIR/server.pfx" ]]; then
  staging="$(mktemp -d "$REGISTRATION_LOCAL_DIR/keys.XXXXXX")"
  trap 'rm -rf "$staging"' EXIT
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
  openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out "$staging/merchant.pem" 2>/dev/null
  openssl pkey -in "$staging/merchant.pem" -pubout -out "$staging/merchant.pub"
  # Readable by the non-root container process. The containing directory is private to this OS user.
  chmod 644 "$staging/ca.crt" "$staging/server.pfx"
  mv "$staging/ca.crt" "$staging/pfx-password" "$staging/merchant.pem" "$staging/merchant.pub" "$REGISTRATION_LOCAL_DIR/"
  mv "$staging/server.pfx" "$REGISTRATION_LOCAL_DIR/"
fi
REGISTRATION_CA_HASH="$(openssl x509 -hash -noout -in "$REGISTRATION_LOCAL_DIR/ca.crt")"
REGISTRATION_PFX_PASSWORD="$(cat "$REGISTRATION_LOCAL_DIR/pfx-password")"
REGISTRATION_MERCHANT_PEM="$(cat "$REGISTRATION_LOCAL_DIR/merchant.pem")"
REGISTRATION_MERCHANT_PUBLIC="$(cat "$REGISTRATION_LOCAL_DIR/merchant.pub")"
export REGISTRATION_CA_HASH REGISTRATION_PFX_PASSWORD REGISTRATION_MERCHANT_PEM REGISTRATION_MERCHANT_PUBLIC
if [[ "$#" == 0 ]]; then set -- up --build -d; fi
docker compose -f docker-compose.yml -f scripts/dev/registration-compose.yml --profile full "$@"
