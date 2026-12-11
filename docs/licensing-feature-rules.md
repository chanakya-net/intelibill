# Licensing feature rules

Rules that span the licensing service and the merchant API and are not in the
[licensing](../src/backend/licensing/architecture_doc/architecture.md) or
[merchant](../src/backend/intelibill/architecture_doc/architecture.md) architecture docs. Setup, keys and operator
steps: [licensing-rollout.md](licensing-rollout.md). Wire contracts: `tests/contracts/licensing/`.

## Enforcement scope

- Licensing computes status and delivers snapshots. It never refuses merchant work directly; its `observeOnly`
  reporting reflects merchant-confirmed `enforcementActivatedAt` read monotonically across confirmed `Applied`
  entitlement acknowledgements (`observeOnly: false` once confirmed, `true` until then, never regressing to `true`).
- The merchant API enforces. Every route has a `LicenceAction`, and the gates (`LicenceGate.EnforcedDenial`, the
  suspension reader, the member seat cap) act for a shop whenever `shop_license_states.enforcement_activated_at IS
  NOT NULL` or `Licensing:EnforcementEnabled` (default `false`, omitted from `appsettings*.json`) is `true`. When
  `Licensing:EnforcementEnabled` is `true`, a shop with no entitlement projection yet is enforced immediately
  against the pending/unverified policy row (blocking trading, general stock, purchase orders and operational
  capacity while keeping basic owner setup, billing, trial start and purchase reachable).
- When `Licensing:EnforcementEnabled` is `true`, the merchant API automatically persists `enforcement_activated_at`
  once per shop on the first valid applied or superseded snapshot and via an idempotent activation sweep for
  previously projected observe-only shops. Once set, `enforcement_activated_at` is one-way and immutable: guarded in
  application code (`ShopLicenseState.ActivateEnforcement`) and enforced by the PostgreSQL
  `BEFORE UPDATE OR DELETE` trigger (`retain_shop_enforcement_activation`) on `shop_license_states`.
- Safe pause: setting `Licensing:EnforcementEnabled` back to `false` pauses further activations and stops enforcing
  unactivated shops, without releasing any already-enforced shop or clearing expiry, trading or security
  suspensions, closures, committed payment or refund outcomes, audit logs, billing documents, or supported offline
  and historical recovery. Temporary commercial relaxation for an enforced shop requires an explicit, reasoned
  complimentary grant—never a configuration bypass.
- An enforced shop's projection grants permission until the earliest of its access end, its next boundary, a
  suspension start, or 48 hours after licensing verified it. Licensing re-verifies within 47 hours.
- **Member seat capacity:** counts `Active` memberships (Owner, Manager or Staff) per shop; pending invitations,
  `Suspended` and `Removed` memberships hold no seat, and `POST /api/shops` seats the bootstrap Owner before any
  entitlement exists without counting. Under enforcement, a null `member_allowance` fails closed on admissions with
  `503 Licence.VerificationUnavailable`, while status-only `MemberRemoval` stays open in every licence phase.
  Seat-consuming admissions acquire locks in order: `licence fence -> users asc (revalidating session) -> shops FOR
  UPDATE -> invitation -> membership`.
- **Keyed bulk stock intake (`POST /api/inventory/inbound/batch`):** freezes ordered row identities and hashes in a
  manifest. Retries with the same key replay committed rows under `Recovery` and check current `NewTrading` access
  for uncommitted rows; mid-batch deadline expiry or unkeyed posting-fence contention answers HTTP `207`.

## Access status and time rules

Contracts: `time-v1.json`, `subscription-status-v1.json`.

- Status is evaluated from stored facts at one instant (`evaluatedAt`) on every read. No scheduler moves a term.
- Every interval is `[start, end)`: an instant equal to an end is outside it. Instants keep microsecond precision.
- `calendar-month-year/1`: boundaries are computed from the retained `Asia/Kolkata` anchor plus an ordinal
  (0 to 1200), never by chaining clipped dates. 31 Jan 10:00 IST runs to 28 Feb, then 31 Mar. An annual 29 Feb
  anchor runs to 28 Feb in common years and 29 Feb in leap years. Anchors are whole seconds.
- `access-grace/1`: only a complete Paid term gets grace, exactly seven elapsed days after paid-through. Trial,
  complimentary and temporary terms, incomplete evidence, a term renewed by a paid successor and a cancellation
  effective at the boundary get none.
- `subscription-access/1`: suspension overrides the state and never moves a deadline; a release reveals only the
  unelapsed interval.
- Missing evidence never becomes access. An unknown calendar or policy version, or a Paid term whose anchor and
  ordinal do not reproduce its dates, reads `NeedsReview` with no grace. A zero price is an explicit price; a
  missing value is never unlimited.
- `renewal/1`: a first purchase or trial conversion starts a fresh anchor at fulfilment. A renewal fulfilled
  before the grace end, or verified as paid before it against an accepted quote, continues the old anchor from
  paid-through and records the grace days it used. Later it starts fresh at restored access.
- A licensing outage answers 503 `Billing.DelegationUnavailable`. The web apps show an outage, never an expiry,
  and render every instant in IST whatever the browser zone.

| Reader | Sees |
| --- | --- |
| Live member of the active shop, any role | Operational status; commercial facts only for the account's billing Owner or Manager |
| Billing Owner or Manager, with or without a shop | Every term of the account with commercial facts, 50 per page |
| Provider Support | Operational status, no price |
| Provider Billing or Licensing Manager | Operational status and commercial facts |
| Platform Owner or Security Administrator alone | 403 `Status.AccessDenied` |

## Shop trial

Contract: `shop-trial-v1.json`.

- Only the shop owner starts a trial. Preview consumes nothing. Confirmation names the exact policy ID, revision
  and terms version; a policy published in between refuses with `PolicyChanged`.
- The window starts at the owner's recorded consent and ends exactly 336 hours later, end-exclusive. A delayed or
  retried delivery keeps that window. A trial has no payment, renewal or grace.
- A shop trials once. History is keyed by the merchant shop ID and survives an account change. Names, owners
  and email addresses never decide eligibility, so a new shop ID for the same business is eligible (known limit).
- Refusal reasons: `AlreadyUsed`, `AffiliationRequired`, `CoverageExists` (the shop already has a term, or
  appears in any paid fulfilment in any account), `PolicyUnavailable`, `ConsentOutsideWindow`, `MemberCap`,
  `AccountCap` (concurrent trials in the account over the whole window).
- A refused delivery is stored as `NeedsReview` with its reason; the same event replays that result.
- A paid fulfilment that loses a race to a committed trial keeps its verified payment as `PaidNeedsReview`.

## Trial extension

- A Licensing Manager with MFA under five minutes old approves an exact end, later than the current end and now.
  The original trial and term stay immutable; an extension appends a revision and a provider-only receipt.
- A reviewed extension may revive an expired trial or exceed the account's concurrent-trial cap. The preview
  discloses the cap breach, and the extended interval counts toward the cap for later standard starts.
- A trial converted by a paid fulfilment cannot be extended (`TrialExtension.NotEligible`).
- The same operation key and payload from the same administrator returns the original receipt, even after expiry.

## Shop affiliation and consent

- A billing Owner or Manager requests an affiliation for a shop ID with one term or explicitly without coverage.
  The request fixes account, shop and term and expires after seven days.
- Only the shop's live owner can consent, in the merchant app. Possession of the link identifies the request and
  grants nothing. Revocation or an ownership change invalidates a grant not yet accepted.
- An accepted decision is durable at the merchant commit and stays pending until licensing acknowledges it.
- Licensing decides under the account lock: the requester must still hold billing authority, the account must be
  open, and the term must be current, have capacity and have no scheduled cancellation. Otherwise the decision
  is stored as **Needs review**.
- A shop has at most one affiliation. A term created by a payment, trial or complimentary grant belongs to the
  shops it names and cannot be selected. An assignment starts at application and keeps the term's end.
- Billing membership never grants shop access, and affiliation writes no merchant membership or business record.

## Entitlement delivery and synchronization status

Contract: `entitlement-snapshot-v1.json`.

- A snapshot is saved in the transaction that changes coverage. It carries a shop revision and an independent
  account restriction revision; a shop change never lowers a newer account restriction, and releasing a
  restriction needs a signed release naming its revision.
- The merchant commits inbox receipt, evidence, projection and acknowledgement together. The HTTP answer to a
  snapshot is only a delivery receipt; the separately signed acknowledgement is the outcome. An older event is
  acknowledged as superseded and changes nothing.
- A retry sends the same bytes with a new assertion and keeps the original verification time.
- Status shows saved and merchant-confirmed revisions separately. **Pending**: queued, retrying or awaiting
  acknowledgement. **Applied**: an acknowledgement confirms both saved revisions. **Needs review**: delivery
  exhausted or a review acknowledgement. An unresolved snapshot still shows the last confirmed revisions.

## Scheduled cancellation and withdrawal

Contract: `subscription-cancellation-v1.json`.

- A live billing Owner or Manager schedules cancellation of an active paid term at its existing paid boundary.
  Paid access runs to that boundary and no grace follows. No money moves and paid facts do not change.
- Confirmation binds the previewed boundary and the full set of affected shops.
- A withdrawal is allowed until the effective instant and restores the original grace. It changes no date,
  price, anchor or shop, and it cannot release a suspension.
- History is append-only: odd revisions schedule, even revisions withdraw the one before. Only a term at an even
  revision takes a capacity change or a new cancellation.
- A stored receipt for the operation key replays unchanged, even after the boundary, and publishes nothing. A
  new request at or after the boundary answers 409 `Billing.CancellationEffective`; a stale version, change or
  end answers 409 `Billing.CancellationConflict`.

## Complimentary grant

Contract: `complimentary-grant-v1.json`. Policy `complimentary-access/1`.

- A Licensing Manager only, with MFA under five minutes old to confirm or recover, grants dated access to shops
  already affiliated with one account with an explicit start, end-exclusive end, member allowance and reason. No
  defaults, no floating slots, no payment, price or grace.
- A recorded start is never moved. A new grant must end in the future. Windows for one shop never overlap;
  adjacent windows are allowed.
- Source shown at an instant: a baseline term (paid or trial) that is suspended, incomplete or needs review
  always stands; a baseline term supplying Active or Grace wins; otherwise a grant covering the instant; then
  the next scheduled source; then the latest ended one. Capacities never add up.
- Suspension applies to whichever source is chosen, so a grant cannot hide it.
- An exact replay by the same administrator answers 200 before any time or version check, so recovery works
  after the grant has ended.

## Billing accounts and membership

- A verified merchant user creates an account explicitly and becomes its only Owner; other members are Managers.
  Nothing derives an account from a shop, email, phone or GSTIN.
- The account ID derives from the caller and the operation key: a retry with the same key and name returns the
  same account, another name answers 409 `Billing.OperationPayloadMismatch`.
- Owner only: invitations, member removal, ownership transfer, capacity changes, coverage transfers and
  replacements, notice contacts, closure. A Manager may also read the account, request affiliations and coverage
  slots, schedule or withdraw a cancellation, use checkout, request refunds and read billing documents. The Owner
  cannot be removed (`Billing.OwnerRemovalForbidden`).
- Invitation: the Owner names a user by verified email or phone; the acknowledgement is the same whether or not
  one matched. It lasts seven days and is accepted in the recipient's signed-in Billing inbox while the inviter's
  Owner membership is unchanged. Acceptance adds one active Manager.
- Ownership transfer: the named recipient has seven days to accept the responsibility policy version shown.
  Acceptance makes the recipient Owner and the former Owner a Manager in one transaction, and fails if either
  membership changed since the proposal.
- Known limit: nothing purges `merchant_billing_delegation_uses` rows.

## Catalogue drafts, publication and retirement

- Only a Licensing Manager reads or saves drafts (Platform Owner alone: 403 `Catalogue.AccessDenied`). A save
  names `expectedVersion`; a stale one answers 409 `Catalogue.DraftVersionConflict`.
- Draft facts are optional and listed as missing until set. Prices are whole INR paise.
- Single-shop: one shop, no extra shops. Multi-shop: at least two shops, extra shops priced only when offered.
  Custom: requires a negotiation reason, no extra shops, never listed in the merchant catalogue.
- Publication is prepare then confirm. Confirming publication requires a live 6-digit TOTP code from the Licensing
  Manager's enrolled authenticator, replacing server-pinned `ApprovedSnapshots` hashes and server-pinned policy
  version strings (`TrialTermsVersion`, `CustomerTermsVersion`, `RefundPolicyVersion`). It needs a complete draft
  (`Catalogue.Incomplete`) and the published trial policy of the same source (`Catalogue.PublishedTrialRequired`);
  a change after prepare answers `Catalogue.PublicationConflict`. A successor retires the plan's previous version.
- `CataloguePublication:Mode` separates `LocalFixture` (Development and Testing) from `Live` (Production).
- Retirement names the published version and its revision, with a reason and recent MFA. The offer leaves the
  catalogue in the same transaction; a saved link still shows the frozen terms. The same administrator recovers
  the result by operation key.

## Checkout quotes and purchase

- A billing Owner or Manager requests a quote from a published plan and the account's applied affiliations. A
  quote is a frozen tax-inclusive INR amount and lasts 15 minutes.
- A switch from an active paid package starts a fresh calendar month or year when the verified payment is fulfilled.
  Checkout credits the unused portion of the current package against the new full price. It calculates consumed value
  from elapsed seconds in the actual paid interval, rounds once to paise, and subtracts that value from the prior
  package price, up to the value funded by receipts and previously applied credit. For example, after 10 days of a 30-day ₹300 term, the credit is ₹200.
- When the credit covers the entire selected price, the current term continues and the customer can renew later.
  The old term continues to supply access until cutover. Payments verified after the quote expires go to billing review.
  A term funding a transferred shop retains that value through the transfer’s paid-through date.
  A switch carries the whole roster. Increasing shop capacity or the member allowance requires the billing Owner.
  Reductions use the scheduled reduction flow. Renewing a newer version of the same plan on the same period
  preserves the existing renewal boundary when the existing capacity can be retained.
- Acceptance must match the quote's revision, snapshot hash, terms version and refund policy version. It happens
  once (`Billing.CheckoutAlreadyAccepted`), creates no payment attempt and grants nothing.
- A renewal is accepted or started only before paid-through plus seven days, whatever the quote lifetime.
- An order takes one attempt (`Billing.PaymentAlreadyStarted`), pinned to provider, account, environment and
  configuration version before any gateway call. A replayed key never dispatches again.
- Only a server-side read of the exact full captured amount, currency, account and provider order fulfils an
  order. A browser success report is only a claim (`PendingVerification`). Access reads `Applying` until the
  merchant acknowledges each shop's snapshot.
- Razorpay is the only real provider (`Payments:Mode = Razorpay`). The simulator (`LocalSimulator`) works only in
  Development and Testing hosts; elsewhere it is refused and its capture route is not mapped. With no usable
  adapter, starting answers 409 `Billing.PaymentUnavailable`.
- Routing: a Platform Owner with MFA under five minutes old selects a configured `Payments:Profiles` entry. New
  attempts then use the stored pin, never `Payments:Mode`. An attempt whose profile is missing reads
  `PendingVerification` and `NeedsReview` and never gets a second provider order.
- **Razorpay verification and recovery:** Razorpay payments expose `created_at` (creation time), not capture time, so
  `verified_payments.capture_time_basis` records `ObservedAtVerification` (versus `ProviderCapture` when the provider
  proves the instant); renewals compare term classification at `created_at` versus verification and hold verified
  funds in `PaidNeedsReview` if boundaries disagree. Verification requires consistent full-capture fields across
  three authenticated reads (order, order payments collection, payment lookup) and ignores uncaptured late
  authorizations auto-refunded in full, while holding any partial, pending or contradictory refund. A pending order
  with failed payments is re-offered only on a proof-free recheck when every failed payment is over four days old
  (clearing Razorpay's three-day late-authorization window). `Payments:Razorpay:Methods` must be configured
  explicitly (no default methods, because configuration arrays merge).
- **Manual payments:** `ManualPayments` is disabled unless explicitly configured. Reference uniqueness uses trimmed,
  uppercased text within `(ReceivingAccountId, Environment)`; keep `ReceivingAccountId`, the 32-byte `ReferenceKey`,
  and the purpose-bound Data Protection key ring stable across `ConfigurationVersion` updates so prior payment
  references and operation replays remain verifiable.

## Payment confirmations and refunds

- Each verified receipt, online or manual, freezes one `payment-confirmation/1` snapshot, even when the payment
  is held for review. A replay never issues another; a failed or unverified capture gets none.
- Readers: a billing Owner or Manager, and provider administrators with the Billing capability only; 25 rows a
  page. The document is plain text, served `no-store`, and is not a tax invoice or GST document.
- Using a receipt's value as plan-switch credit reduces the amount available to refund against that receipt.
  For example, applying ₹200 of a ₹300 receipt leaves at most ₹100 refundable.
- A refund request (Owner or Manager) names a confirmation, an amount within its unrefunded balance and a reason.
  It approves nothing, moves no money and changes no access.
- Approval needs the Billing capability and MFA under five minutes old. It reserves the amount and records one
  explicit access treatment (`Preserve`, `EndAt` or `TermAdjustment`); nothing is inferred from the amount. A
  request is decided once (`Refund.AlreadyDecided`).
- Known limit: the refund worker runs only in Development and Testing hosts and sends only to the simulator or a
  Razorpay `Test` pin. In any other host an approved refund is never sent.

## Reviewed shop reopening

- A Licensing Manager with MFA under five minutes old reopens one shop for one closure. The same administrator,
  key and payload get the original decision; otherwise `Reopening.PayloadMismatch`.
- The shop needs an Active, non-trial term with complete evidence and a future paid-through
  (`Reopening.CoverageRequired`). Reopening creates no term and moves no date.
- The current shop owner consents in the merchant app, which issues a `CNS` reference. Consent must postdate the
  closure and a reference is used once. The merchant rechecks the owner's membership and its version at review; a
  mismatch answers `Reopening.ConsentRequired`.
- A shop under several closures stays closed until the last is reviewed. A surviving suspension still applies.
- The merchant reports received separately from enforced. Review never enrolls enforcement.

## Administrator recovery

The reviewer's steps are in [licensing-rollout.md](licensing-rollout.md#administrator-recovery).

- Neither path bypasses MFA. Each ends every session, retires the authenticator and leaves only a 15-minute
  enrollment credential with no business access. Verifying a new authenticator issues ten new recovery codes.
- Recovery code: email, password and one unused code. Unused codes stay valid until the new authenticator is
  verified. Redeeming the last code also needs a continuation key that the browser generates and the
  administrator saves first; it reopens a lapsed enrollment until MFA is verified or a reviewed reset replaces it.
- Reviewed reset: a platform owner with the recovery-review capability and MFA under five minutes old issues a
  one-use code valid for 24 hours, shown once. It voids all unused recovery codes. Redeeming it needs the
  account password, so the reviewer alone cannot take over an account.
- A reviewer cannot reset themselves (`Admin.RecoverySelfReview`). A reset that would leave no other active,
  MFA-enrolled platform owner is refused (409 `Admin.LastRecoverableOwner`).
- A password alone never reopens enrollment for an administrator with recovery history.
- Evidence references accept only compact token characters (no spaces or `@`), so they cannot carry an address or a
  narrative. Audit rows and logs never hold an email, password, code, continuation key or evidence reference.
- Two-person approval is deliberately not required.

## Readable references and pickers

- A reference is a type prefix plus eight random Crockford Base32 characters (`ACC-8M7P-K9V2`). It never changes
  and is independent of names and dates.
- A picker submits the canonical record ID. Labels are never parsed, and the server validates the record and its
  parent again on submit.
- A shop registration carries name, city and reference only: no owner contact, address, tax or bank details.
