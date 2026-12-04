# Identity mail: manual setup

The merchant API sends verification, password reset, invitation and security-notice mail over SMTP from an
encrypted outbox. Email sign-up, recovery and invitations need a transport and an outbox key. Environment
variables use `__` (`Email__Host`); `appsettings.Development.json` uses nested sections (`Email:Host`).

## 1. Local delivery

### Mailpit (default)

[Mailpit](https://mailpit.axllent.org/) captures mail and sends nothing outside the machine. The full Docker
stack (`docker compose --profile full up -d`) starts it and points both APIs at it. Read the mail at
`http://localhost:8025`.

For a merchant API that runs on the host:

1. Start Mailpit alone: `docker compose --profile full up -d mailpit` (SMTP on `127.0.0.1:1025`).
2. Run the API in `Development` with these settings.

| Key | Value |
|---|---|
| `Email__Enabled` | `true` |
| `Email__LocalCapture` | `true` |
| `Email__Host` | `localhost` |
| `Email__Port` | `1025` |
| `Email__FromEmail`, `Email__FromName` | Any non-empty values |
| `Identity__OutboxKey` | Output of `openssl rand -base64 32` |
| `App__BaseUrl` | The web origin the links must open, for example `http://localhost:4200` |

Rules:

- `Email:LocalCapture` sends without TLS or authentication. Startup refuses it outside `Development` and
  `Testing`, and with any host other than `localhost`, `127.0.0.1`, `::1` or `mailpit` (the compose service).
- Without a valid `Identity:OutboxKey` a Development API still starts, but email enrolment and email change
  answer `503 Auth.EmailUnavailable` and password reset answers `503 Auth.EmailDeliveryUnavailable`. The log
  does not say which setting is missing.
- Captured messages hold live single-use links. Do not paste them into issues, pull requests or logs.

### A real SMTP provider

Any provider with username and password authentication works, for example
[Resend over SMTP](https://resend.com/docs/send-with-smtp). Set `Email__LocalCapture=false` and `Email__Host`,
`Email__Port`, `Email__Username`, `Email__Password`, `Email__FromEmail` and `Email__FromName`, plus the outbox
key and base URL above. Keep the password out of tracked files.

- The connection is always encrypted: STARTTLS when `Email__UseStartTls=true` (the default, with port 587),
  implicit TLS when it is `false`.
- Certificate revocation checking is skipped in `Development` and `Testing` only, because macOS cannot complete
  the lookup and the TLS handshake fails there. Every other environment keeps the check.

## 2. Configure Azure delivery and encrypted mail storage

Both Dev APIs send through one authenticated SMTP account on port 587 with STARTTLS. Their managed identities
read the values through versionless Key Vault references. OpenTofu (`.tofu/envs/dev/mail.tf`) names the
secrets; an authorised operator creates them.

1. Create these secrets in the Dev Key Vault.

   | Key Vault secret | Value | Setting it feeds |
   |---|---|---|
   | `dotplus-smtp-host` | SMTP server | `Email__Host`, `AdminMail__Host` |
   | `dotplus-smtp-username` | SMTP username | `Email__Username`, `AdminMail__Username` |
   | `dotplus-smtp-password` | SMTP password | `Email__Password`, `AdminMail__Password` |
   | `dotplus-smtp-from-email` | Verified sender address | `Email__FromEmail`, `AdminMail__FromEmail` |
   | `identity-mail-aes-key` | Base64 32-byte key for the Merchant mail outbox | `Identity__OutboxKey` |

   `Email__*` and `Identity__OutboxKey` belong to the Merchant API, `AdminMail__*` to the Licensing API. For an
   existing database keep the existing `identity-mail-aes-key` (see [section 3](#3-the-outbox-key)). For a new
   database generate one with `openssl rand -base64 32` and write it straight to the vault.
2. Grant the Licensing API identity `Key Vault Secrets User` on each of the four SMTP secrets. OpenTofu does
   not: it grants the Merchant API identity that role on the whole Dev vault, and the Licensing API identity
   only on the secrets of its own Console vault.

   ```bash
   vault_id="$(tofu -chdir=.tofu/envs/dev output -json key_vault | jq -r .id)"
   principal="$(tofu -chdir=.tofu/envs/dev output -json licensing | jq -r .identities.app.principal_id)"
   for name in dotplus-smtp-host dotplus-smtp-username dotplus-smtp-password dotplus-smtp-from-email; do
     az role assignment create --role "Key Vault Secrets User" --assignee-object-id "$principal" \
       --assignee-principal-type ServicePrincipal --scope "$vault_id/secrets/$name"
   done
   ```

3. Remove the `enable_mail_delivery = false` override from the Dev tfvars and apply the reviewed plan before
   deploying application images ([first deployment](../.tofu/README.md#first-deployment)). While the override
   is set the Merchant API receives `Email__Enabled=false`, and the real image refuses to start with that.
4. After the images are deployed, check `/health/ready` on the Merchant API, send one message to the Dev test
   inbox and open its link. Check Licensing delivery with a Provider Console invitation.

The infrastructure workflow refuses a plan that would change or remove a live `Email__*`,
`Identity__OutboxKey` or `AdminMail__*` setting (`.tofu/scripts/guard-dev-live-settings.sh`).

## 3. The outbox key

`Identity:OutboxKey` encrypts queued mail bodies, which contain live links, and queued identity SMS.

- Every replica that shares a database uses the same key, across restarts.
- There is one active key and no fallback to an old one. After a change, messages queued under the old key
  cannot be decrypted: each fails its five delivery attempts and is abandoned, and the recipient must request
  a new link.
- To rotate, let queued mail deliver or expire (security notices stay eligible for one day), replace the vault
  value, then restart every replica together.
- Outside `Development` and `Testing` the API refuses to start unless `Email:Enabled=true`,
  `Email:LocalCapture=false`, the host, credentials and sender are set, `App:BaseUrl` is an absolute `https`
  URL and the key decodes to 32 bytes. OpenTofu sets `App__BaseUrl` from the web ingress FQDN.
- `/health/ready` includes an `identity-mail` check. It is Unhealthy on a deployed replica that cannot queue
  mail, and Degraded (still ready) when a message has used its five attempts or the oldest pending message is
  more than five minutes old.

## 4. Rules for operators

- An address is a credential only after its owner proves it. Never set `users.is_email_verified` by hand
  because an address exists.
- An account that has held a shop membership (`users.requires_operator_recovery`) and has no verified email
  cannot bind its first email itself: the API answers `409 Auth.RecoverySupportRequired`. Verify the email
  before creating or joining a shop. No operator recovery tool exists, and clearing the flag in the database
  is not a recovery procedure: it hands a business account to whoever controls the mailbox.
- SMTP acceptance is not inbox delivery. After changing a transport, send one message to a real inbox.
