# Email ownership: manual setup

This feature needs a working mail transport before users can complete email signup. New email signup requests do not create a user, password, shop, or session. The mailbox owner chooses their password after opening the verification email.

## 1. Choose a development mail transport

### Resend: delivery to an actual inbox

1. Create a free [Resend account](https://resend.com/signup).
2. Create a sending API key. Store the key in local user secrets or the deployment secret store.
3. For solo testing, use `onboarding@resend.dev` as the sender and the email address associated with your Resend account as the recipient.
4. To send to other testers, add a domain you control in Resend, publish the DNS records it supplies, and wait for verification. Then use a sender address on that domain.

Configure the API with these settings; the SMTP password is the Resend API key:

| Configuration | Value |
|---|---|
| `Email__Enabled` | `true` |
| `Email__Host` | `smtp.resend.com` |
| `Email__Port` | `587` |
| `Email__UseStartTls` | `true` |
| `Email__Username` | `resend` |
| `Email__Password` | Your sending API key, supplied as a secret |
| `Email__FromEmail` | `onboarding@resend.dev` for solo testing, or your verified sender |
| `Email__FromName` | `Intelibill` |

Use `:` instead of `__` when setting keys through .NET user secrets. Do not put credentials in tracked settings files. Keep click tracking disabled for security mail.

MailKit verifies certificate revocation by default and macOS cannot complete that OCSP/CRL lookup, so the TLS handshake with a real provider fails there with `SslHandshakeException: An incomplete certificate revocation check occurred`. `MailKitSmtpClientFactory` therefore skips the check in Development and Testing only. Production and every other environment keep it, which is what `MailKitSmtpClientFactoryTests` pins. A local run that must exercise the production setting can relay through Mailpit instead of relaxing it.

Provider references, checked 22 October 2026: [SMTP settings](https://resend.com/docs/send-with-smtp), [test sender restrictions](https://resend.com/docs/knowledge-base/403-error-resend-dev-domain), [domain verification](https://resend.com/docs/dashboard/domains/introduction). The free tier has provider quotas; use local capture for repeated automated tests.

### Mailpit: local capture

[Mailpit](https://mailpit.axllent.org/about/) captures email and displays it in a browser. It does not deliver messages to Gmail or other external inboxes.

The full Docker stack already includes it — `docker compose --profile full up -d`
starts Mailpit alongside the API, which is configured to relay to it. Nothing
below is needed in that case; read the captured mail at `http://localhost:8025`.

For an API running on the host instead, start Mailpit on its own:

```sh
docker run --rm --name intelibill-mailpit \
  -p 127.0.0.1:1025:1025 \
  -p 127.0.0.1:8025:8025 \
  axllent/mailpit
```

Open `http://localhost:8025` to inspect messages and follow verification links. Run the API in `Development` and configure:

| Configuration | Value |
|---|---|
| `Email__Enabled` | `true` |
| `Email__LocalCapture` | `true` |
| `Email__Host` | `localhost` |
| `Email__Port` | `1025` |
| `Email__UseStartTls` | `false` |
| `Email__Username`, `Email__Password` | Empty |
| `Email__FromEmail` | `noreply@intelibill.test` |
| `Email__FromName` | `Intelibill development` |

The local capture host is restricted. If the API runs in a container, use the explicitly supported `mailpit` service hostname rather than `localhost`. Production SMTP requires TLS and authentication.

`Email__Enabled` alone is not enough: `IIdentityMailOutbox` reports itself unavailable unless it also holds `Identity__OutboxKey`, a base64-encoded 32-byte key it encrypts stored message bodies with. Without it every enrolment request answers `503 Auth.EmailUnavailable` — "Verification email is unavailable or this address cannot be used" in the browser — and nothing in the log says which of the two settings is missing. The compose stack sets both.

## 2. Configure Azure delivery and encrypted mail storage

The Dev Azure APIs use authenticated DotPlus SMTP on port 587 with STARTTLS.
Their managed identities resolve the connection values and sender address from
versionless Key Vault references. The deployed Merchant API requires mail and
an outbox encryption key to start.

1. Create the following secrets directly in the Dev Key Vault using an
   authorized operator account.

   | Key Vault secret name | Value |
   |---|---|
   | `dotplus-smtp-host` | SMTP server |
   | `dotplus-smtp-username` | SMTP username |
   | `dotplus-smtp-password` | SMTP password |
   | `dotplus-smtp-from-email` | Verified sender address |
   | `identity-mail-aes-key` | Separate base64 32-byte key for the Merchant outbox |

   Keep the established outbox key for any existing database. Generate a new
   one for a fresh database using a trusted session, then place it directly
   in Key Vault and protected backup storage.
2. The Merchant API identity receives `Key Vault Secrets User` through the
   Dev vault module. For a fresh setup, give the Licensing API identity
   `Key Vault Secrets User` at each of the four SMTP secret scopes in the
   same vault. Use that identity's principal ID from the Dev
   `licensing` output. The Licensing Console session and MFA secrets use
   their own vault and assignments.
3. Remove the first-time `enable_mail_delivery = false` override after the
   secrets and grants are ready. Review the Dev plan for both APIs'
   references and the Merchant outbox reference, then apply the approved plan
   before deploying the application images. GitHub Actions uses the same
   references from the Dev OpenTofu root.
4. After deploying the real images, verify the Merchant API is ready and
   delivers a test message. Use the Provider Console invitation flow to
   verify Licensing delivery.

- Set `App__BaseUrl` to the frontend origin used by the recipient, including its scheme and port. A local frontend and a deployed frontend need different values. Azure infrastructure already derives this from the web ingress FQDN; verify that it is the intended recipient-visible HTTPS origin.
- Set `Identity__OutboxKey` to a securely generated, base64-encoded 32-byte key. Generate one with `openssl rand -base64 32`, then place it directly in secret storage.
- Keep the same outbox key across restarts and all API replicas that share the database. Retain it with the encrypted pending mail during backups and recovery.
- Do not rotate the outbox key while pending messages still require it. Drain or expire that work before a coordinated rotation. This feature's key setting is not a complete managed key-rotation system.
- Disabled or invalid mail configuration must not be treated as successful delivery. A request being accepted into the queue also does not establish inbox receipt.

Verification links expire after 30 minutes; recent-authentication proofs expire after five minutes and work once. The initial shared destination budget is one send per minute and five per hour. A throttled or ineligible request retains the generic accepted response. The worker polls every five seconds, uses a 30-second SMTP timeout, and attempts delivery at most five times within the mail expiry window.

Password-reset links travel the same way. The reset request stores the token hash and queues the encrypted link in one transaction, so a provider outage delays the message instead of losing it, and a rollback leaves neither. Reset links expire after 15 minutes; a newer request, a used token or an expired token makes the worker drop the queued message without sending it. Changing or resetting a password queues a non-bearer "Your Intelibill password was changed" notice to the verified address in the same transaction. Reset links are built from `App__BaseUrl` only; the request carries no origin.

`/health/ready` includes an `identity-mail` check: Unhealthy when a deployed replica cannot queue mail, Degraded (still ready) when a message exhausted its five attempts or the oldest pending message is more than five minutes old. A provider outage therefore shows up for operators without draining every replica.

Verification tokens are stored as hashes. The mail queue needs the actual link to deliver it, so its payload is encrypted. Never include real tokens, full verification links, or mail payloads in screenshots, PRs, logs, or deployment evidence.

For rotation, first close identity requests and let pending delivery finish or expire; security notices may remain eligible for one day. Retain the old key with its database backups. After confirming that no live queued ciphertext needs it, replace the vault value and coordinate a new API revision/restart across every replica before reopening writes. Versionless vault references can refresh independently, so do not update the key during active processing. This release has one active encryption key and no old-key fallback. SMTP API key rotation is separate: publish the replacement credential, restart/verify delivery, then revoke the prior credential in Resend.

## 3. Apply migrations before the release

Deployed environments use the existing migration job, which must succeed before the new API/frontend revisions serve traffic. API startup does not apply migrations.

For an explicitly selected local development database:

```sh
dotnet ef database update \
  --project src/backend/intelibill/Intelibill.Infrastructure \
  --startup-project src/backend/intelibill/Intelibill.Api
```

Supply the mail settings, link origin, and shared outbox key before enabling enrollment. Deploy the matching API and frontend contracts together.

## 4. Ownership review

Every account that has ever held a shop membership carries `users.requires_operator_recovery`, set by the database when the membership is inserted and never cleared by an ordinary write. Such an account cannot bind a first verified email or phone through a self-service route: the request answers `409 Auth.RecoverySupportRequired`, and the account's shop and financial records stay intact. A support-required response must not be bypassed by changing database flags.

Do not bulk set `IsEmailVerified=true` because an address exists. An email match is insufficient evidence of account ownership. Ownership/security changes invalidate prior access and refresh credentials.

Establish verified email through Account security **before creating or joining a shop**. Account security is available without a shop.

Resolve ownership with the merchant and a reviewed recovery procedure that removes untrusted credentials and invalidates sessions atomically. **No privileged operator recovery console or turnkey recovery command is implemented.** Mailbox access alone must not silently transfer an existing business account, and flipping recovery/verification flags is not a recovery procedure.

Staff join a shop through invitations (`POST /api/shops/{shopId}/invitations`): the invited person accepts from their own verified account, and the shop receives a membership, never control of that person's sign-in details.

## 5. Perform a delivery and security smoke test

Use a dedicated test mailbox and disposable development data:

1. Request email signup. Confirm the UI shows a check-inbox message and has no authenticated session; protected shop creation must fail before confirmation.
2. Observe the email in the actual inbox or Mailpit. Choose a fresh password on the confirmation page, finish registration, and sign in.
3. Try the same link again and an expired link; both must fail. After the resend cooldown, request another link and confirm the earlier link is no longer usable.
4. Try an existing address and confirm the request response does not reveal account existence. Check destination limits also apply when email case or whitespace changes.
5. Confirm the removed provider endpoints are gone: `POST /api/auth/login/external`, `login/external/init`, `login/external/callback` and the `GET /auth/{google,facebook}/callback` relays all answer 404, and the sign-in page offers no provider button.
6. With a verified account and no shop, open Account security from shop setup, verify email, then return to shop setup. Confirm mandatory onboarding resumes when leaving Account security; authentication must still be required.
7. Request an email change. Confirmation requires a session for the same existing account as well as the mailbox token; on a different device, sign in with the original email first. Confirm anonymous and different-account attempts fail without consuming the proof. The old address remains active until confirmation, notifications reach the appropriate addresses, and old access/refresh credentials fail afterward.
8. With queued mail present, restart the API using the same outbox key. Confirm delivery can continue. Simulate a provider outage and verify retries do not create additional usable proofs.

Record timestamps, safe message IDs, and pass/fail outcomes. Actual inbox receipt is a manual external check; SMTP acceptance alone is insufficient evidence.

## 6. Release gates and rollback

Run normal backend build/tests and frontend tests/build without hiding dependency-audit failures. Feature tests executed with diagnostic overrides do not establish a clean release gate. Fix any outstanding vulnerable dependencies before public release.

Rollback must stop new enrollment and preserve challenge, audit, encrypted mail, and key material needed for inspection or recovery. Do not restore an older API that automatically links accounts by matching email. Keep schema compatibility in the rollback decision.

No live Resend account/domain setup, Azure secret resolution, infrastructure apply, production migration, or actual inbox delivery is established by automated tests. Complete and record these external checks manually; a passing mocked transport test does not validate delivery or a safe production rollout.
