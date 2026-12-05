# Licensing and merchant services: local stack, trust and operations

Notes for running the merchant API and the licensing service together. Feature rules:
[licensing-feature-rules.md](licensing-feature-rules.md). Deployed environments: [.tofu/README.md](../.tofu/README.md).

## Local Docker stack

```bash
scripts/dev/start-registration-stack.sh         # build and start both APIs and both web apps
scripts/dev/start-registration-stack.sh up -d   # start again; reruns migrations and grants
scripts/dev/start-registration-stack.sh down    # stop and keep data
```

- The script runs `docker-compose.yml` (profile `full`) with `scripts/dev/registration-compose.yml` and passes its
  arguments to Compose. `docker compose up -d` without a profile starts PostgreSQL only.
- `down -v` deletes `postgres_data` (both databases) and `licensing_keys` (the licensing Data Protection key ring).
- Without the overlay there is no admin MFA or session-signing key, so provider sign-in is unavailable, and the
  two services do not trust each other.
- After `postgres` and `db-bootstrap` the merchant and licensing branches are independent. A failed migration
  blocks only its own API and web; start the other with `... up -d frontend` or `... up -d admin-frontend`.
- The one-shot migration and grant jobs run on every `up`, which is how a new migration is applied and granted.
  An API restart never migrates.
- `licensing-runtime-role` and `db-bootstrap` fail on an unexpected role attribute, membership or owner. Fix the
  role as the superuser; do not edit the check.

| Service | Loopback port | Override |
| --- | --- | --- |
| Merchant API / web | `5277` / `4000` | `INTELIBILL_MERCHANT_API_PORT` / `INTELIBILL_WEB_PORT` |
| Licensing API / admin web | `5278` / `4001` | `INTELIBILL_LICENSING_API_PORT` / `INTELIBILL_ADMIN_WEB_PORT` |
| Mailpit UI / SMTP | `8025` / `1025` | `INTELIBILL_MAILPIT_UI_PORT` / `INTELIBILL_MAILPIT_SMTP_PORT` |
| PostgreSQL (all interfaces) | `5432` | `INTELIBILL_POSTGRES_PORT` |

| Database | Owner and migrator | Runtime login |
| --- | --- | --- |
| `intelibill_dev` | `intelibill` (superuser) | `intelibill_app` |
| `intelibill_licensing_dev` | `intelibill_licensing_migrator` | `intelibill_licensing_app` |

Passwords are public development values in `docker-compose.yml`. Both runtime logins are `NOSUPERUSER
NOBYPASSRLS NOINHERIT`, own nothing, cannot create objects and can connect only to their own database: PUBLIC
`CONNECT` is revoked on both, so any other login needs its own `GRANT CONNECT`.

## How the two services trust each other locally

The script creates `.env.registration/` (git-ignored) on first use: a local CA, a server certificate for
`licensing-api`, four distinct merchant RSA signing keypairs (`merchant`, `billing-delegation`,
`shop-affiliation`, `shop-trial`), the admin MFA and session-signing keys (`mfa-key`, `session-key`), and
`mfa-key.fingerprint`.

- Licensing also listens on `https://licensing-api:8443` inside the Compose network; the merchant container
  trusts the local CA.
- All four merchant-to-licensing signed channels are wired with separate 3072-bit RSA keypairs (each generated
  lazily if its `.pem` or `.pub` is missing, so existing checkouts with `server.pfx` pick up new channels without
  regenerating TLS trust):
  - `EntitlementDelivery` (merchant-to-licensing): `local-shop-registration`
  - `MerchantBillingDelegation` / `MerchantBillingVerification`: `local-billing-delegation`
  - `ShopAffiliationDelivery`: `local-shop-affiliation`
  - `ShopTrialDelivery`: `local-shop-trial`
- Licensing-to-merchant entitlement snapshots are still not wired locally because they require HTTPS on the
  merchant backend (`backend`) and a licensing-side `EntitlementDelivery` signing key. To exercise snapshot
  delivery, add the licensing-to-merchant keys under [Signed channels](#signed-channels) or use the integration
  fixtures.
- `INTELIBILL_ADMIN_MFA_LOCAL_KEY` and `INTELIBILL_ADMIN_SESSION_SIGNING_KEY`, when exported in the environment,
  take precedence over `.env.registration/mfa-key` and `.env.registration/session-key`.
- On first startup, the script records a 16-hex-character SHA-256 fingerprint of the effective admin MFA key in
  `.env.registration/mfa-key.fingerprint`. Later startups (excluding teardown and inspection commands such as
  `down`) refuse to start if the effective key's fingerprint no longer matches, preventing `503 Mfa.KeyUnavailable`
  from breaking existing administrator TOTP secrets and recovery codes.
- The fingerprint sits beside the key, so it cannot notice both being deleted together. For that case the script
  refuses to generate a new `mfa-key` while the stack's `postgres_data` volume exists. If no administrator has
  enrolled MFA in that database yet, rerun with `INTELIBILL_ACCEPT_NEW_MFA_KEY=1`; otherwise restore the key or
  reset the volume with `down -v`.
- Keep `.env.registration/` as long as you keep the databases. The certificate lasts 365 days; deleting
  `server.pfx` makes the next run regenerate the CA and server certificate, and deleting a channel's `.pem`/`.pub`
  regenerates that channel's keypair.

## Tests that span both services

```bash
scripts/dev/test-integration.sh --licensing
scripts/dev/test-integration.sh --licensing -- --filter-class '*CommerceContinuityTests'
bash scripts/dev/test-licensing-stack.sh --case all      # isolated Compose project; then --case cleanup
```

- The licensing integration suite starts real merchant and licensing hosts. CI does not run it for a
  merchant-only change, so run it by hand when a merchant change touches licence enforcement, delegation or
  offline permits.
- `INTEGRATION_TEST_PARALLELISM` sets the slot count (at most 8 by default; CI uses 4). Lower it only when
  several suites share one Docker host. Do not set `maxParallelThreads` in `xunit.runner.json`.
- Browser tests are skipped unless `<NAME>_RUN_BROWSER=1` is set (for example `ACCESS_STATUS_RUN_BROWSER`). Build
  both web apps first.
- `test-licensing-stack.sh` refuses a `LICENSING_STACK_PROJECT` that does not match `intelibill-licensing-stack-*`
  (default `intelibill-licensing-stack-local`), so it never targets the developer stack.
- It ignores `.env` and unsets every `COMPOSE_*` and `INTELIBILL_*` variable, so local port overrides do not apply.

## Operations

### Signed channels

Each channel has its own RSA key; a key reused for another purpose is refused. With Key Vault the key ID (`kid`)
is the key version.

| Channel | Merchant | Licensing |
| --- | --- | --- |
| Calls for a user | `MerchantBillingDelegation:LicensingOrigin`, `KeyVaultKeyId` | `MerchantBillingVerification:PublicKeys:<kid>` |
| Affiliation decisions | `ShopAffiliationDelivery:KeyVaultKeyId` | `ShopAffiliationDelivery:PublicKeys:<kid>` |
| Trial consents | `ShopTrialDelivery:KeyVaultKeyId` | `ShopTrialDelivery:PublicKeys:<kid>` |
| Snapshots, replies, registrations | `EntitlementDelivery:Enabled`, `PeerOrigin`, `KeyVaultKeyId`, `PublicKeys:<kid>` | the same four |

- `LocalKeyId` and `LocalPrivateKeyPem` replace `KeyVaultKeyId` in Development and Testing only.
- Rotation: if a signer uses a versionless reference, first pin the accepted version on every replica. Create the
  new version, add its public key on every verifier replica, then move the signer. Wait at least 60 seconds (the
  assertion lifetime) after the last old signature before removing the old public key. Remove a revoked key at
  once.
- A versionless merchant delegation key follows the current version within five minutes. If licensing does not
  accept it yet, the merchant answers 503 `Billing.DelegationUnavailable` and logs `UpstreamAuthentication`.
- Keep both clocks synchronized. Licensing allows no tolerance for a future `iat` and rejects an assertion at its
  expiry, so a trailing licensing clock causes intermittent 503s.
- All licensing replicas share one Data Protection key ring (`AdminBootstrap:DataProtectionKeyDirectory`). Keep
  it with the database: queued notice mailbox proofs are ciphertext under it.

### Grants, ingress and switches

- SQL functions are executable by the licensing runtime only by explicit grant. After every licensing migration
  rerun the grant step: locally any `up`; deployed, the bootstrap script with `-v post_migration=true`.
- Enable WebSocket upgrades for `/api/admin/live/**` (admin web and licensing API) and `/hubs/billing-updates`
  (merchant). The admin connections are WebSocket-only and need no connection affinity.
- `Notifications:ChangeDriven` (licensing) and `BillingChangeHints:Enabled` (merchant) default to true; turning
  either off restores polling.

### Delivery in Needs review

- An entitlement event is retried with backoff capped at five minutes and becomes `DeadLetter` after 12
  attempts. Status then shows **Needs review** with the failure code and keeps the last confirmed revisions.
- Find the event in `entitlement_outbox`, then fix the cause: peer origin, key trust on both sides, receiver
  health, clocks. The merchant's routine reconciliation (every `EntitlementDelivery:ReconciliationSeconds`,
  default 900) then makes licensing issue a fresh snapshot.
- A shop registration (`shop_registration_outbox`) reaches `NeedsReview` after 12 attempts or a 400 or 409 from
  licensing, and the merchant logs `Shop registration delivery delayed`. Alert on it. After repairing the cause
  (check licensing `shop_registration_conflicts` for a digest conflict), replay as the merchant database operator:

```sql
BEGIN;
SELECT set_config('app.registration_worker', 'on', true);
UPDATE public.shop_registration_outbox SET state = 'Pending', attempts = 0, lease = NULL, due_at = clock_timestamp()
WHERE event_id = :'event_id'::uuid AND state = 'NeedsReview';
COMMIT;
```

Replay keeps the original payload, event ID, revision and digest.

### Payments and notices

- A `Payments:Profiles` entry is pinned by provider, account, environment and `ConfigurationVersion`. Changed
  credentials need a new version. Never reuse a version or remove a profile that has payments: refunds and
  recovery resolve the original pin, and a rebound pin is refused as `ConfigurationReused`.
- A notice email in `Uncertain` may have reached SMTP before its receipt was saved. Treat it as unresolved.

### Administrator recovery

Rules are in [licensing-feature-rules.md](licensing-feature-rules.md#administrator-recovery). For a reviewed reset:

1. Verify the person through a channel recorded before the incident (video, in person, or a call back to a
   number on file). Email to the account address alone is not verification.
2. Use a ticket reference as the evidence reference. Details go in the ticket, not in InteliBill.
3. Hand over the 24-hour reset code on that same channel, never by email, chat or the ticket.
4. For suspected compromise, review the account's device sessions and audit history after re-enrollment.

Name at least two platform owners: a sole owner can recover only with their own codes, and if every owner loses
both authenticator and codes, recovery is a database change under change control. After changing
`AdminMfa:ActiveKeyId`, keep every earlier key that an authenticator or unused recovery code still depends on.
