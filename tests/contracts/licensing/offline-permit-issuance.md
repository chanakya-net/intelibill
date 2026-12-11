# OfflinePermitIssuance — Signed offline permit

The merchant API issues a signed, versioned `OfflineLicensePermitV1` bound to one shop, user, authentication session, device and invoice lease. It is issued from the entitlement verified when the lease was reserved (`GrantSnapshotV1`) and ends at the earliest deadline the server knows. Contract: `offline-permit-v1.json`.

## Issuer and verifier contract

| Step | Production call | Rule |
|---|---|---|
| Reservation | `IOfflineLicencePermitIssuer.CaptureGrantAsync(session, lease)` | Runs inside the reservation's read-committed transaction, before the new lease is saved. It proves live actor authority (including a usable matching refresh credential) before exposing any commercial licence outcome, isolates first-use key retention in a savepoint rolled back on any refusal, rechecks auth, licence, lease and clock after the signer returns (with or without a signature) and again after key retention, stages one grant row for the same save and never commits. A lease that already exists is refused (`OfflinePermit.LeaseNotNew`), so a legacy lease can never be anchored later. |
| Snapshot capture | `IOfflineLicencePermitIssuer.StartSnapshotCapture(session, grantId, leaseId, deviceId)` | Server-owned capture context fixing snapshot, grant and lease scope at start. Enumerating `StreamAsync` to the matching completion record produces the immutable `OfflineSnapshotCompletion` with the server-stamped completion instant; early exit, cancellation or error leaves it null. Genuinely empty completed streams (`BatchCount == 0`) are supported. The completion object is the proof: the issuing host recognizes that instance (a weak table keyed by object identity) for as long as the caller holds it, whatever other captures begin. A copy with equal values, a completion made on another host and an invalidated one are refused, so the caller must issue from the capture it streamed, on the same host. |
| Snapshot completion | `IssueAsync(new OfflinePermitRequest(session, grantId, completion, tillSessionId))` | Validates the host's own completion object against retained `offline_expiry_evidence` rows, preserves `completion.CompletedAt` across waits/retries, rejects unverified `tillSessionId` when tills are disabled, checks the half-open `[NotBefore, ValidUntil)` window after waits, and replays stored permits only when every immutable completion identity field matches and the instant lies inside `[NotBefore, ValidUntil)`. |
| Historical proof | `VerifyAsync(signedPermit, expectedScope, at)` | Uses only the shop's retained public keys, the expected scope and the instant being judged. |

## Signing key

The `OfflineLicensePermit` configuration section uses the named merchant signing-key facility: `LocalKeyId` + `LocalPrivateKeyPem` (Development and Testing only) or `KeyVaultKeyId` with `PublicKeyId` + `PublicKeyPem` pinning the public half of that exact key version. The key must not be shared with any other signing section. A single five-second budget bounds both key resolution and signing while authority locks are held, and expected key-provider or cryptographic failures (including an unusable local key) map to `OfflinePermit.SigningUnavailable` without logging provider messages or key material while preserving caller cancellation. Every signature is verified against the public key before anything is stored, and the public key (DER SubjectPublicKeyInfo and its SHA-256) is retained per shop in `offline_license_verification_keys` the first time it signs for that shop.

Grants and permits are RS256 compact tokens with distinct protected types (`intelibill-offline-grant+v1`, `intelibill-offline-permit+v1`). The protected header is matched byte-for-byte as canonical ASCII without fallible JSON string decoding, and the payload is canonical: fixed member order, no whitespace, lowercase hyphenated GUIDs, UTC instants with six fractional digits. Anything else is rejected as `OfflinePermit.Malformed`, without key lookup for malformed headers.

## Deadline

`validUntil` is the earliest of the caps below; the window is `[notBefore, validUntil)` with `issuedAt = notBefore`. On a tie the earlier row names `limitingReason`.

| Reason | Source |
|---|---|
| `AuthorityFreshness` | Original grant's `authorityVerifiedAt` + 48 h (the older of the account and shop heads). |
| `LicenceEnd` | Original grant's deadline: access end, next boundary or scheduled suspension. |
| `CurrentLicenceEnd` | The same deadline from the head fenced at issue. It only shortens; a more generous head never extends an old reservation. |
| `DeviceFreshness` | Server clock at the authenticated reservation + 48 h. |
| `AuthDeadline` | Earlier of the session and usable matching refresh-credential ends, frozen at reservation and read again at issue; a session without a usable matching refresh credential is refused. |
| `LeaseExpiry` | The lease's stored expiry. |
| `FiscalYearEnd` | Start of the fiscal year after the leased series (1 April 00:00 IST). |
| `SnapshotLifetime` | Server-recorded snapshot completion (`CompletedAt`) + 48 h. |
| `StockEvidenceExpiry` | Earliest retained lot evidence of the snapshot; absent only for a genuine complete empty snapshot. |
| `TillDayEnd` | End of the caller's open till session's business day, when the shop runs till sessions. |

Reservation follows verification and capture follows reservation, so for facts this server writes `DeviceFreshness`, `SnapshotLifetime` and `StockEvidenceExpiry` can tie with or trail `AuthorityFreshness` but not precede it while their constants stay at 48 hours and 7 days. Their arithmetic and tie order are pinned by `offline-permit-v1.json`.

A new 48 hours, a renewal or a new grace period needs a new verified reservation. A suspension or closure in effect, lost membership or session, an expired/missing refresh credential, a changed membership or session-scope version, or stale or incoherent proof refuses issuance. Refusals write nothing.
