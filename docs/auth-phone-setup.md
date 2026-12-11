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

Set `PhoneAuth__Enabled=true` and `PhoneAuth__LocalCapture=true`. Nothing leaves the machine:
`LocalCaptureSmsSender` writes the message, code included, to the application log at Information level with the
number masked. That is the only place a code is logged, so startup refuses `PhoneAuth:LocalCapture` outside
`Development` and `Testing`.

## 3. Twilio

Twilio is the only transport implemented: startup refuses any other `PhoneAuth:Provider`, and another vendor
means a new `ISmsSender`. The API posts to `https://api.twilio.com` directly.

Set `PhoneAuth__Enabled=true`, `PhoneAuth__LocalCapture=false`, and secrets `PhoneAuth__AccountSid` and
`PhoneAuth__AuthToken`, plus either `PhoneAuth__FromNumber` or `PhoneAuth__MessagingServiceSid` (the messaging
service wins when both are set). `PhoneAuth__DltEntityId` and `PhoneAuth__DltTemplateId` must be both empty or
both set; startup refuses one without the other.

Routing to Indian numbers:

- Both DLT values empty: the international gateway. It needs no TRAI DLT registration, replaces the sender id
  with a random short code and rejects shortened URLs, which is why the message carries no link.
- Both set: the domestic gateway, the production route. It requires a registered DLT entity, header and
  template, and the template must match the body this application sends.

A trial account is enough for a rehearsal; it delivers only to recipient numbers verified in the Twilio
console ([Twilio messaging docs](https://www.twilio.com/docs/messaging)).

## 4. National number parsing

Code-length, lifetime, attempt and rate-limit bounds live on `PhoneAuthOptions` and are range-checked at startup.
`PhoneAuth:DefaultCountryCode` only selects a national rule defined in `PhoneNumberFormat`
(`Intelibill.Domain/ValueObjects`): only `+91` has one (ten digits starting with 6 to 9; a leading zero is
refused, never rewritten). Supporting another country's national format requires adding its rule there.

## 5. Before enabling on a deployed environment

1. Run one real-delivery rehearsal: sign-up, sign-out, and sign-in on a second device.
2. Review the provider, template and consent configuration for the DLT route the deployment will use.

To turn phone sign-in off again, set `PhoneAuth:Enabled=false`. The challenge routes answer 503; no account is
deleted and no session is revoked.

The code commits only to the `ISmsSender` seam and one Twilio implementation. The vendor for production
traffic to Indian numbers is undecided.
