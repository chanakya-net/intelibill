# Cross-Service Stack, Signed Channels, and Operations

Cross-service rules for running and operating the merchant API and the licensing service together. Deployed Azure setup: [.tofu/README.md](../.tofu/README.md).

## Local two-service stack traps (`scripts/dev/start-registration-stack.sh`)

- **`.env.registration/` MFA key & database volume coupling**: first startup records a SHA-256 fingerprint of `.env.registration/mfa-key` in `mfa-key.fingerprint` (`INTELIBILL_ADMIN_MFA_LOCAL_KEY` and `INTELIBILL_ADMIN_SESSION_SIGNING_KEY` override the local files when exported). Later `up` runs refuse a mismatched fingerprint and refuse to generate a fresh `mfa-key` while the `postgres_data` volume already exists, preventing silent `503 Mfa.KeyUnavailable` lockouts. Pass `INTELIBILL_ACCEPT_NEW_MFA_KEY=1` only when no administrator has enrolled MFA in that database; otherwise restore the key or wipe both with `scripts/dev/start-registration-stack.sh down -v` and `rm -rf .env.registration/`.
- **Selective rotation**: deleting `server.pfx` or `backend.pfx` regenerates the local CA and both server certificates together on the next `up`; deleting a single channel's `.pem`/`.pub` pair regenerates only that channel.
- **Role checks**: `db-bootstrap` and `licensing-runtime-role` fail closed on unexpected role attributes, memberships, or object ownership — repair the database role as superuser rather than editing the check.

## Cross-service integration tests

```bash
scripts/dev/test-integration.sh --licensing
scripts/dev/test-integration.sh --licensing -- --filter-class '*CommerceContinuityTests'
bash scripts/dev/test-licensing-stack.sh --case all   # isolated project; follow with --case cleanup
```

- **Sequential runs only**: `scripts/dev/test-integration.sh` generates and deletes `Internal/Generated` Wolverine handler folders in both APIs, so concurrent invocations collide.
- **CI scope gap**: CI skips the `--licensing` suite on merchant-only diffs; run it manually whenever a merchant change touches licence enforcement, delegation, or offline permits.
- **Parallelism & browser flags**: tune slot count only via `INTEGRATION_TEST_PARALLELISM` (never set `maxParallelThreads` in `xunit.runner.json`). `<NAME>_RUN_BROWSER=1` suites require building both web apps first.

## Operations

### Signed channels

Each channel (`MerchantBillingDelegation` / `MerchantBillingVerification`, `ShopAffiliationDelivery`, `ShopTrialDelivery`, `EntitlementDelivery`) requires a dedicated RSA key; cross-purpose key reuse is refused.

- **Staged key rotation**: if a signer uses a versionless Key Vault reference, first pin the accepted version on every replica. Create the new key version, add its public key on every verifier replica, then switch the signer. Wait at least 60 seconds (assertion lifetime) after the last old signature before removing the old public key (remove compromised keys immediately). Versionless merchant delegation keys refresh within five minutes (`503 Billing.DelegationUnavailable` / `UpstreamAuthentication` if licensing does not trust the new version yet).
- **Zero future-skew clocks**: licensing permits zero future `iat` tolerance and rejects assertions at expiry; keep host clocks synchronized.

### Grants, ingress and switches

- **Post-migration function grants**: licensing runtime roles execute SQL functions only by explicit grant — rerun `scripts/db/bootstrap-environment-databases.sql -v post_migration=true` after every deployed licensing migration (automatic on local `up`).
- **WebSocket paths**: enable WebSocket upgrades on `/api/admin/live/**` (stateless, no sticky affinity needed) and `/hubs/billing-updates`.
- **Immutable payment profile pins**: never reuse or delete a `Payments:Profiles` `ConfigurationVersion` that has recorded payments — refunds and recovery resolve the original pin and reject rebound versions (`ConfigurationReused`). Treat `Uncertain` notice emails as potentially delivered to SMTP.

### Outbox replay and administrator recovery

- **`shop_registration_outbox` manual replay**: after 12 attempts or a `400`/`409` from licensing (`Shop registration delivery delayed`), inspect `shop_registration_conflicts` in the licensing database, fix the root cause, and replay as the merchant database operator (preserving payload, event ID, revision, and digest):

  ```sql
  BEGIN;
  SELECT set_config('app.registration_worker', 'on', true);
  UPDATE public.shop_registration_outbox
  SET state = 'Pending', attempts = 0, lease = NULL, due_at = clock_timestamp()
  WHERE event_id = :'event_id'::uuid AND state = 'NeedsReview';
  COMMIT;
  ```

- **Administrator MFA reset verification**: verify identity over a pre-recorded non-email channel (video, in person, or callback to a number on file), record only a compact ticket ID as the evidence reference (no PII or narrative in InteliBill), and deliver the 24-hour reset code over that same channel — never via email, chat, or ticket. Keep at least two active MFA-enrolled platform owners, and retain old `AdminMfa:Keys:<id>` entries while any authenticator or unused recovery code still references them.
