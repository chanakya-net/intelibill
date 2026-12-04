# Phone verification: manual setup

Phone sign-in is off unless a deployment turns it on. With `PhoneAuth:Enabled` unset or `false`, the
`/api/auth/phone/*` challenge routes answer `503 Auth.PhoneEnrollmentUnavailable`,
`GET /api/auth/phone/availability` answers `{"enabled": false}` and the web client hides the option.

Neither `docker-compose.yml` nor `.tofu/` sets a `PhoneAuth` value, so it is off in the local stack and in
Azure Dev. Enabling it in Azure Dev needs the settings below added to the Merchant API in OpenTofu first.

## 1. Keys

| Key | Purpose |
|---|---|
| `Identity__PhoneCodeKey` | Base64 32-byte HMAC key under which codes are stored |
| `Identity__OutboxKey` | Base64 32-byte key that encrypts queued SMS; shared with [identity mail](auth-email-setup.md#3-the-outbox-key) |

Generate each with `openssl rand -base64 32` and supply it as a secret.

- Startup does not check these keys. With phone sign-in enabled and either key missing or malformed, code
  requests answer `503 Auth.PhoneDeliveryUnavailable`.
- Changing `Identity:PhoneCodeKey` invalidates outstanding codes only. They live for `CodeLifetimeMinutes`, and
  the holder requests a new one.

## 2. Local capture

| Key | Value |
|---|---|
| `PhoneAuth__Enabled` | `true` |
| `PhoneAuth__LocalCapture` | `true` |

Nothing leaves the machine. `LocalCaptureSmsSender` writes the message, code included, to the application log
at Information level with the number masked. That is the only place a code is logged, so startup refuses
`PhoneAuth:LocalCapture` outside `Development` and `Testing`.

## 3. Twilio

Twilio is the only transport implemented: startup refuses any other `PhoneAuth:Provider`, and another vendor
means a new `ISmsSender`. The API posts to `https://api.twilio.com` directly.

| Key | Value |
|---|---|
| `PhoneAuth__Enabled` | `true` |
| `PhoneAuth__LocalCapture` | `false` |
| `PhoneAuth__Provider` | `Twilio` (the default) |
| `PhoneAuth__AccountSid`, `PhoneAuth__AuthToken` | Twilio credentials, supplied as secrets |
| `PhoneAuth__FromNumber` or `PhoneAuth__MessagingServiceSid` | One is required; the messaging service is used when both are set |
| `PhoneAuth__DltEntityId`, `PhoneAuth__DltTemplateId` | Both empty or both set; startup refuses one without the other |

Routing to Indian numbers:

- Both DLT values empty: the international gateway. It needs no TRAI DLT registration, replaces the sender id
  with a random short code and rejects shortened URLs, which is why the message carries no link.
- Both set: the domestic gateway, the production route. It requires a registered DLT entity, header and
  template, and the template must match the body this application sends.

A trial account is enough for a rehearsal; it delivers only to recipient numbers verified in the Twilio
console ([Twilio messaging docs](https://www.twilio.com/docs/messaging)).

## 4. Code policy

All values are range-checked at startup.

| Key | Default | Allowed |
|---|---|---|
| `PhoneAuth__CodeLength` | `6` | 6 to 10 |
| `PhoneAuth__CodeLifetimeMinutes` | `5` | 1 to 30 |
| `PhoneAuth__MaxAttempts` | `5` | 1 to 10 |
| `PhoneAuth__ResendSpacingSeconds` | `60` | 15 to 600 |
| `PhoneAuth__DestinationSendsPerHour` | `5` | 1 to 50 |
| `PhoneAuth__DefaultCountryCode` | `+91` | A country code, or empty to require international format |

`DefaultCountryCode` only selects a national rule that exists in `PhoneNumberFormat`
(`Intelibill.Domain/ValueObjects`). Only `+91` has one: ten digits that start with 6 to 9. A number with a
leading zero is refused, never rewritten. Another country's national format needs its rule added there.

## 5. Before enabling on a deployed environment

1. Run one real-delivery rehearsal: sign-up, sign-out, and sign-in on a second device.
2. Review the provider, template and consent configuration for the DLT route the deployment will use.

To turn phone sign-in off again, set `PhoneAuth:Enabled=false`. The challenge routes answer 503; no account is
deleted and no session is revoked.

The code commits only to the `ISmsSender` seam and one Twilio implementation. The vendor for production
traffic to Indian numbers is undecided.
