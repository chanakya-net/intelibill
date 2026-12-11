# PermitLeaseBinding — Lease evidence and snapshot permit delivery

The merchant API attaches versioned grant evidence to reserved invoice leases and delivers the signed `OfflineLicensePermitV1` through the NDJSON offline snapshot stream when bound to a lease. The web client keeps the offline enablement order (offline app pack, complete stock snapshot, invoice lease), requests one bound snapshot for an anchored lease, verifies structural and binding agreement, stores the permit on the lease record in IndexedDB, and displays the exact IST reconnect deadline in Manage Shop.

## Wire contract (`offline-permit-delivery-v1.json`)

| Path | Wire addition | Compatibility |
|---|---|---|
| `POST /api/sales/invoice-leases/reserve` | Trailing optional `licenceEvidence`: `{ version: 1, grantId, grantSha256, keyId }` (`null` for legacy/unanchored leases). | Older clients ignore the extra member; new clients treat `null`/absent as a legacy lease and never send snapshot binding parameters. |
| `GET /api/sales/offline-snapshot/stream` | Optional query group `leaseId`, `grantId`, `deviceId` (all three required together; partial or empty binding answers HTTP `400`) plus optional `tillSessionId` (read only when bound). | Unbound requests remain byte-compatible (`schemaVersion: 4`, zero `licencePermit` records). Bound requests emit one `{"type":"licencePermit","licencePermit":{...}}` record immediately before `complete`, and stamp `complete.completedAt` from the capture completion instant. |
| `licencePermit` (`status: "issued"`) | `{ version: 1, status: "issued", leaseId, grantId, snapshotId, permitId, keyId, signedPermit, notBefore, validUntil, limitingReason }` | `grantSha256` inside `signedPermit` matches the lease's `licenceEvidence.grantSha256`; `snapshotCompletedAt` matches `complete.completedAt`. |
| `licencePermit` (`status: "refused"`) | `{ version: 1, status: "refused", leaseId, grantId, snapshotId, refusalCode }` | Code only, never a description; `complete` still follows so stock snapshot delivery is not broken. |

## Reservation fallback contract

Inside `ReserveInvoiceLeaseCommandHandler`'s transaction, `IOfflineLicencePermitIssuer.CaptureGrantAsync(session, lease)` runs after `invoiceLeaseRepository.AddAsync(lease)` and before `SaveChangesAsync`:

- **Legacy fallback (commits unanchored lease, `licenceEvidence: null`, zero evidence rows)**: `OfflinePermit.SigningUnavailable`, `OfflinePermit.AuthorityUnavailable`, and non-enforced `Licence.*` outcomes (excluding `Licence.Busy`) confirmed by re-reading `IShopLicenceFence.ReadTradingDenialAsync` in the same transaction. `OfflinePermit.SigningUnavailable` is answered only while auth, licence, lease and clock bounds still hold after the signer's wait.
- **Refuse and roll back (no lease, no sequence consumption, zero evidence rows)**: `Auth.SessionInvalidated` (including a session lacking a usable refresh credential), `OfflinePermit.ScopeMismatch`, `OfflinePermit.LeaseNotNew`, `OfflinePermit.KeyRebound`, `OfflinePermit.Busy`, `Licence.Busy`, `OfflinePermit.OutsideValidity`, `OfflinePermit.DeadlineReached`, and enforced `Licence.*` denials. A signer failure after one of these bounds passed answers that bound rather than `OfflinePermit.SigningUnavailable`; caller cancellation is never mapped to fallback.
