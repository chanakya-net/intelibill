# Offline sales: operating policy

For shop leads and support. Offline billing keeps one counter running through a short loss of connectivity. An
offline invoice is already in a customer's hands, so it is never dropped, renumbered or recreated: it syncs, or
it becomes a review case. Design:
[merchant API](../../src/backend/intelibill/architecture_doc/architecture.md#offline-selling),
[merchant web](../../src/frontend/intelibill/architecture_doc/architecture.md#rules-for-every-workflow).

## Enabling a device

- Only an Owner or Manager enables offline billing, and only while the device reaches the API. Enabling downloads
  the app files and a catalogue snapshot and reserves a range of invoice numbers.
- An enablement covers one shop, one browser profile on one device, and the person and sign-in session that
  enabled it; the signed permit names all of them. Another user on that browser, Staff included, has no permit
  and cannot bill offline. Staff cannot enable a device.
- Another browser profile, OS account or private window, or cleared browser storage, is a new device.
- Pilot recommendation: one offline counter per shop until multi-device reconciliation is proven in operation.
- Use a dedicated browser profile with OS login and screen lock: it holds queued invoices, the invoice range,
  prices, stock and customer names. Do not share it or leave it unattended.

## Limits

| Limit | Value | Held by |
|---|---|---|
| Invoice range | 200 numbers, at most 1000 | `InvoiceLeaseDefaults.DefaultBlockSize`, `MaxBlockSize` |
| Range renewal | below 25 numbers left | `InvoiceLeaseDefaults.RenewalThreshold` |
| Range lifetime | 7 days | `InvoiceLeaseDefaults.LeaseDurationDays` |
| Snapshot warning | every 4 hours of age | `STALE_INTERVAL_4H` |
| Snapshot refused | older than 48 hours | `MAX_OFFLINE_AGE_MS` |
| Sign-in usable offline | 48 hours after it was last verified | `OFFLINE_AUTH_GRACE_WINDOW_MS` |
| Synced invoices kept on the device | 3 days | `deleteOldSyncedRecords` |

- The range, snapshot and permit renew only while online, for the person who enabled the device. Bring the device
  online before a shift and after a long outage.
- An exhausted or expired range, an old snapshot or an ended permit blocks new offline sales and keeps the cart.
  Reconnect; if the app asks for offline billing to be turned on again, an Owner or Manager does it.
- A number that was printed or queued is never reused, and no number is ever reused by hand.

## Selling offline

- Payment is cash, UPI, card or credit (due). Offline UPI and card are attested by the cashier, who checked the
  payment outside the app; the app cannot verify them.
- A due sale needs a customer already in the snapshot. Customers cannot be created offline.
- Expired goods that need a manager's approval cannot be sold offline.
- With till sessions on, the cashier needs their own open session for the day, opened while online. Check queued
  invoices before counting the drawer: see [merchant feature rules](../merchant-feature-rules.md).

## Sync states

| State | Meaning | What to do |
|---|---|---|
| `Pending` | Queued, waiting for the API | Bring the device online, signed in as the person who issued it. |
| `Syncing`, `Synced` | Being sent; accepted | Nothing. |
| `SyncedWithWarnings` | Accepted, with a review case | An Owner or Manager reviews the case. |
| `Failed` | Not accepted yet; sent again on the next sync | Reconnect. If it stays, export a support bundle. |
| `NeedsReview` | Held by the server for a decision | An Owner or Manager resolves the case. |

- The person who issued an invoice submits it. An invoice sent by someone else is held for review, not posted.
- A queued invoice is a real sale. Do not bill it again online and do not recreate it by hand.

## Review cases

Cases are in the reconciliation console (`/sales/offline-reconciliation`).

- Staff can only escalate a case they filed. An Owner or Manager gets the actions the case's evidence supports.
- No action edits, renumbers or deletes an invoice. A resolution replays the stored invoice unchanged, links it to
  a sale or stock adjustment that exists, or acknowledges an informational difference.
- Stock shortage: the invoice posts, the server consumes the stock it has and opens a stock variance case. Check
  physical stock, later sales, wastage and returns, record a stock increase for the missing quantity on that
  batch, then link it to the case.
- An invoice issued in a month that is now closed waits (`ClosedPeriodReview`) until an Owner reopens the month. When
  that month was closed by a filed GST return, reopening requires `acknowledgeFiledReturn: true` (audited on the filed
  return); the late offline invoice keeps its original `doc_date` and its GST outward ledger lines carry forward to the
  next open GST return period (`return_period`) so the filed figures never change. Under QRMP, filing an IFF leaves the
  posting month open: late offline B2B invoices for that month carry forward to the next month while late B2C invoices
  stay in the open quarter.
- An invoice whose GST document the tax profile refuses posts without one and opens an informational case
  ([GST matrix](../gst-invoice-capability-matrix.md)). Because no GST document was issued, it has no GST outward
  ledger rows and appears in GST ledger gaps (`GET /api/gst/outward-ledger/gaps`) until resolved.
- Device-printed HSN/SAC codes are preserved as issued on the synced document. If the item master's HSN/SAC
  changed after the snapshot was downloaded, the invoice still posts with the printed code and records the
  warning `HSN on device differs from item master` (no blocking review case).
- Give support the device ID, the client sale ID and the invoice number.

## Switching a shop from unregistered to GST with offline devices

- When any device still holds an unexpired offline invoice range under the previous unregistered profile, GST activation is held (`TaxProfile.ActiveOfflineLeasesRemain`) and Shop Settings displays the earliest eligible activation time.
- The shop owner starts an **offline cutover drain** (`POST /api/shops/{shopId}/tax-profile/offline-cutover`). While draining, new old-profile offline ranges and permit renewals are paused, while online sales and queued receipt sync continue normally. Cancelling before activation restores normal eligibility; a late cancel after activation is a safe no-op.
- Once the conservative expiry boundary passes, the owner activates GST with a fresh invoice series. Genuine receipts issued before expiry on the old offline range remain recoverable: syncing them after lease expiry opens a historical-lease reconciliation case (`OfflineReconciliation.HistoricalLeaseReviewRequired`) that the owner resolves with `RetryHistoricalLease`, posting the original unregistered receipt number and tax facts unchanged.
- After activation, offline devices must refresh their catalogue snapshot online before issuing new GST invoices; unreviewed pre-existing sellables are refused offline until approved by the owner.

## Recovery and retiring a device

- Never clear site data, uninstall the app, reset the browser profile or hand the device to another shop while
  it holds unsynced invoices. The browser holds the only copy.
- The "Retiring this browser" panel in the console says whether the browser is safe to clear. It covers only the
  current shop: switch to every shop that billed on the browser and check each one.
- When a device cannot sync, export a support bundle from the console on that device and confirm the files are
  saved. A bundle holds every undelivered invoice and no sign-in data; one file carries at most 100 invoices.
- An Owner or Manager imports the bundle on another browser. Every imported invoice opens a review case; nothing
  posts until it is approved. Keep the files until every invoice is recovered.
- Lost or stolen device: end the sign-in sessions of the people who used it. Its unsynced invoices can be
  recovered only from a bundle exported earlier.

## Switching the service worker off

To switch the worker off, serve Angular's `safety-worker.js` as `ngsw-worker.js`; never serve Angular's bare
worker ([why](../../src/frontend/intelibill/architecture_doc/architecture.md#protected-api-cache-isolation)).
While it is served it deletes every `ngsw:` cache, the app files included, so offline billing cannot open. Queued
invoices in IndexedDB survive.
