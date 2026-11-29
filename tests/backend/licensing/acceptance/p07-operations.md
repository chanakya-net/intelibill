# OperationsReconciliation Operations Acceptance — Notifications, Reporting and Operator Workflows

This record closes slice **OperationsReconciliation** ([#932](https://github.com/chanakya-net/intelibill/issues/932)) under parent PRD [#829](https://github.com/chanakya-net/intelibill/issues/829) (InteliBill Licensing P07 — Reminders, Reporting and Operator Workflows, user stories 1–10). It composes the merged P07 slices (#924–#931) across fixed-clock PostgreSQL, local Mailpit capture, both shipping Angular web builds, live loopback browser journeys, and an isolated full-stack Docker Compose demonstration. Fresh-start scope only: newly created shops and newly generated facts, with no legacy migration or pre-release backfill paths.

## Environment, Baseline and Evidence Boundaries

- **Issue baseline SHA**: `d12fb1af4cce5530aa31ad6a16075321b7c00447` (includes #931 BillingNavigation `ed3717a36` and the #963 pooled licensing fixture change `7eb86bab9`).
- **Acceptance artifacts in this slice**:
  - `tests/backend/licensing/integration/OperationsReconciliationTests.cs` — composed paid-before-send renewal, Mailpit capture, duplicate dispatcher scopes, and current access reconciliation.
  - `tests/backend/licensing/integration/OperationsReconciliationTests.Finance.cs` — composed multi-shop receipt, equal-value control account, partial refund `Timeout` → `Processed`, SQL reconciliation, authorized resolution reads, and `401` session revocation vs `403` Support denial.
  - `tests/backend/licensing/acceptance/notice-email-delivery/fixture-transport.py`, `notice-email-delivery/demo.sh`, `tests/backend/licensing/browser/notice-email-delivery.spec.ts`, and `tests/backend/licensing/browser/operations-reconciliation-operator-checkout.ts` — opt-in (`OPERATIONS_RECONCILIATION_COMPOSE=1`) full Compose multi-shop checkout, money report, missing-invoice keyboard navigation, Support denial, and PostgreSQL reconciliation.
  - `tests/backend/licensing/acceptance/p07-operations.md` — this repeatable acceptance record.
  - No product code, API contract, migration, dependency, or production configuration changes.
- **Verification toolchain**: `.NET SDK 10.0.300` from `/usr/local/share/dotnet` (satisfies `global.json` `10.0.105`, `latestMinor`); `Bun 1.3.11` (`bun install --frozen-lockfile`); Node `v24.22.2`; Playwright Chromium from the lockfile; PostgreSQL `postgres:17-alpine` and `axllent/mailpit:v1.33` via Testcontainers and Docker Compose on Docker Engine `29.8.2` (OrbStack).
- **Evidence provenance boundaries**:
  - **Routed release-bundle Playwright specs** (`audit:ui:release`, `audit:release`) verify the shipping Angular production bundles across all 9 locales, viewports, keyboard/focus flows, and contract shapes against fixture HTTP answers. They do not prove live API/PostgreSQL behavior.
  - **Opt-in live loopback browser facts** (`LicenceNoticePlanningBrowserTests`, `ReminderSuppressionBrowserTests`, `AccessTimelineBrowserTests`, `AccessAttentionBrowserTests`) verify Chromium against real loopback merchant/licensing APIs, real PostgreSQL, signed delivery, local simulator, and Mailpit.
  - **Guarded Compose stack** (`OPERATIONS_RECONCILIATION_COMPOSE=1 bash tests/backend/licensing/acceptance/run-notice-email-delivery-stack.sh`) verifies source-built containers, explicit migration jobs, runtime DB grants, worker process-loss recovery (`Uncertain` delivery state), Mailpit SMTP capture, and live multi-shop checkout/reporting.
  - **No live provider or external delivery**: all payments use `development-simulator` (`Environment = Development`), all mail uses local Mailpit with synthetic `.test` / `.invalid` addresses, and bank settlement remains `Unavailable` (`amountPaise = null`) everywhere.
- **Post-commit evidence location**: measured command outputs, `.trx` files, Playwright logs, screenshots, `compose/operations-reconciliation-operator.json`, `compose/operations-reconciliation-postgres.tsv`, and `pr-handoff.md` live outside the repository under `.run-with-it/issues/932/evidence/<commit>/<attempt>/`. This committed guide pins the repeatable recipe, invariants, and pre-commit red/green proofs so the verified commit SHA stays immutable.

## Prerequisite Setup

Run from the repository root with the repository-pinned toolchain:

```bash
export DOTNET_ROOT=/usr/local/share/dotnet
export PATH="<bun-1.3.11-dir>:<node-v24-dir>:$DOTNET_ROOT:$PATH"
test "$(bun --version)" = 1.3.11 && node --version && dotnet --version
bun install --frozen-lockfile
(cd src/frontend/licensing && bun x playwright install chromium)
umask 077
export OPERATIONS_RECONCILIATION_EVIDENCE_DIR="${RUN_WITH_IT_ISSUE_DIR:?}/evidence/$(git rev-parse HEAD)/${RUN_WITH_IT_ATTEMPT_ID:?}"
mkdir -p "$OPERATIONS_RECONCILIATION_EVIDENCE_DIR"/{postgres,live,merchant,suppression,timeline,operator,compose,merchant-release,admin-release}
```

Use the default integration parallelism for ordinary local runs (do not lower `INTEGRATION_TEST_PARALLELISM`), and run each `scripts/dev/test-integration.sh` invocation sequentially.

## Behavior-First Red and Green Controls (Observed Pre-Commit)

Both new acceptance facts were verified behavior-first by exercising their final cross-surface oracles against live intermediate states before completing each scenario driver:

| Fact | Intermediate state / sensitivity test | Observed RED failure | Completed GREEN result |
| --- | --- | --- | --- |
| `OperationsReconciliationTests.RenewalReconcilesNoticeDeliveryAndCurrentAccess` | Purchased target & control terms, drained entitlements, planned `PaidMinus7Days`, confirmed `Pending` and zero claims at `due − 1µs`, then ran `AssertSuppressedDeliveryAsync` before driving renewal and dispatch. | `Assert.Equal() Failure: Expected: "Suppressed", Actual: "Pending"` at `OperationsReconciliationTests.cs:116` (`Total: 1, Failed: 1`). | Passed (`Total: 1, Passed: 1`) after confirming renewal at `due`, exercising two concurrent dispatcher scopes, draining to idle, verifying `Suppressed/SourceNoLongerCurrent` with zero target mail, `SmtpAccepted` with matching Message-ID for control, and successor deadlines on merchant shop/account and provider overview. |
| `OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention` | Purchased identical 3-shop packages (`12,000` paise) on target and control accounts, requested `6,000`, approved `4,500` (`Preserve`), drove simulator `Timeout` → `Unknown`, passed all pre-confirmation checks (including account/order-identity distinction against equal-value control), then ran `AssertAfterConfirmationAsync` while the refund remained `Unknown`. | `Assert.Equal() Failure: Expected: "4500", Actual: "0"` at `OperationsReconciliationTests.Finance.cs:168` (`Total: 1, Failed: 1`). | Passed (`Total: 1, Passed: 1`) after driving `Timeout` → `Processed` at distinct fixed instants, confirming `4,500` once, verifying `RefundAttention` cleared while `MissingInvoice` remained, following authorized destination reads, removing `billing` via `CatalogueAdminFixture.GrantAsync`, distinguishing `401` revoked session from `403` valid Support session, and verifying unchanged SQL row counts. |

Fast-loop commands used for both red and green runs:

```bash
scripts/dev/test-integration.sh --licensing --filter 'FullyQualifiedName~OperationsReconciliationTests.RenewalReconcilesNoticeDeliveryAndCurrentAccess' --logger 'console;verbosity=normal'
scripts/dev/test-integration.sh --licensing --filter 'FullyQualifiedName~OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention' --logger 'console;verbosity=normal'
```

## Composed Acceptance Scenarios

### 1. Paid-Before-Send Renewal Suppression, Boundaries and Duplicate Workers

`OperationsReconciliationTests.RenewalReconcilesNoticeDeliveryAndCurrentAccess` (`SubscriptionRenewalFixture` with `ReminderSuppressionTests.Start` and Mailpit):

1. Purchases independent monthly packages for `target` and `control`, drains signed entitlement delivery, and runs `NotificationPlanner` (`LicenceNoticePlanningTests.RunPlannerPassAsync`). Captures the immutable `notification_jobs` ID, scope, threshold (`PaidMinus7Days`), `due_at`, and `notification_email_deliveries` ID (`Pending`).
2. Sets the fixed clock to `due_at − 1µs` (`TimeSpan.FromTicks(10)`): a dispatcher pass returns `false` and Mailpit records zero captures for both accounts.
3. Advances to exact `due_at`, confirms renewal on `target` via `RenewAsync` (`Verified / Fulfilled / Applying`), executes two independent dispatcher scopes concurrently (`Task.WhenAll(DeliverOnceAsync, DeliverOnceAsync)`), drains mail and signed entitlement delivery to idle.
4. Verifies across `notification_jobs`, `notification_email_deliveries`, append-only `notification_email_events`, live Billing preview (`/api/admin/accounts/{id}/notifications`), and Mailpit:
   - `target`: job retained as `Scheduled`, delivery `Suppressed`, event trail `Leased/Leased,Suppressed/SourceNoLongerCurrent`, zero Mailpit captures, Billing preview reports `Suppressed / SourceNoLongerCurrent` with null `captureUrl`.
   - `control`: job `Scheduled`, delivery `SmtpAccepted`, single Mailpit capture with exact Message-ID `<deliveryId:N>@notices.intelibill.invalid`, Billing preview `captureUrl` query matches `message-id:<deliveryId:N>@notices.intelibill.invalid`.
5. Reconciles current access to the successor term: merchant shop status (`Active`, `paidThrough = successorEndsAt`, `graceEndsAt = successorEndsAt + 7d`), merchant account subscriptions (`Scheduled` successor term with exact `startsAt`/`paidThrough`), and provider access overview (`Allowed`, `Active / Paid`, `nextChange.at = successorEndsAt`, `stateAfter = Grace`).
6. Lock overlap, lease fencing, short/custom terms, trial/paid/grace thresholds, and closure/suspension suppression are verified in the same PostgreSQL run by the named `LicenceNoticePlanningTests`, `NoticeEmailDeliveryTests`, and `ReminderSuppressionTests` facts listed below.

### 2. Multi-Shop Receipt, Partial Refund Confirmation, SQL Totals and Capability Downgrade

`OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention` (`RefundApprovalTests.StartAsync`):

1. Purchases two 3-shop monthly packages (`12,000` paise each) on separate `target` and `control` accounts so amount-only reconciliation cannot distinguish them.
2. On `target`, requests `6,000` paise against the payment confirmation, approves `4,500` paise with `Preserve` and fresh MFA, and drives the original simulator refund through `Timeout` at `+1 min`.
3. Before confirmation: provider money report lists two distinct receipts (`24,000` gross, `3` shops each, distinct `factId`/`accountId`/`orderId`); target-scoped report shows `12,000` gross (`1` receipt), `0` confirmed refunds, `12,000` net, `4,500` `Unknown` uncertain refund, and `bankSettlement = Unavailable (null)`; finance attention lists `RefundAttention/ReconcileRefund` (`Unknown`) and `MissingInvoice/UploadAccountingInvoice` on the exact order.
4. At `+3 min`, sets simulator outcome `Processed`, pumps concurrently (`Task.WhenAll(PumpRefundsAsync, PumpRefundsAsync)`), and pumps again at `+8 min`: `RefundAttention` clears, gross stays `12,000` (`1` capture for `3` shops), confirmed refunds rise by `4,500` exactly once (`eventAt = confirmedAt`), net drops to `7,500`, `MissingInvoice` remains on the same order, and `bankSettlement` stays `Unavailable (null)`.
5. Follows returned identities to `/api/admin/accounts/{account}/refund-requests` (`Confirmed`, `4500`) and `/api/admin/accounts/{account}/orders/{order}/billing-documents` (`paymentConfirmations = 1`, `documents = []`).
6. Removes `billing` via `CatalogueAdminFixture.GrantAsync` (leaving `support` only). Re-queries the original report, queue, refund, and document URLs:
   - Prior session returns **401 Unauthorized** (session revoked on capability change) with `Cache-Control: no-store` and no leaked IDs/amounts.
   - Fresh valid `support` session returns **403 Forbidden** with `Cache-Control: no-store` and no leaked IDs/amounts.
   - Underlying PostgreSQL financial table row counts remain unchanged.

### 3. Guarded Full Compose Demonstration (`OPERATIONS_RECONCILIATION_COMPOSE=1`)

`OPERATIONS_RECONCILIATION_COMPOSE=1 NOTICE_EMAIL_DELIVERY_EVIDENCE_DIR="$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/compose" bash tests/backend/licensing/acceptance/run-notice-email-delivery-stack.sh`:

1. Starts a uniquely named isolated Compose project (`--build`, migrations, runtime role verification, local HTTPS/signing keys, Mailpit). Enables `Payments__Mode=LocalSimulator`, `CataloguePublication__Mode=LocalFixture`, and `ShopAffiliationDelivery` keys in the private Development override **only** when `OPERATIONS_RECONCILIATION_COMPOSE=1`. Leaves `Reporting:InvoiceIssuanceTarget` unset so the missing target policy stays explicit.
2. Completes all NoticeEmailDelivery notification delivery, Mailpit recipient, and worker SIGKILL process-loss checks first:
   - Synthetic recipients: Hindi billing owner (`owner@notice-email-delivery.test`, `hi-IN`, 1 capture), English billing manager (`manager@notice-email-delivery.test`, `en-IN`, 1 capture plus `Uncertain` ledger after worker kill before commit), Tamil shop owner (`shop@notice-email-delivery.test`, `ta-IN`, 1 shop-only capture with no account ID or `/billing` link), Bengali opt-in contact (`contact@notice-email-delivery.test`, `bn-IN`, 2 captures: proof + reminder without account link), zero captures for shop staff (`staff@notice-email-delivery.test`) and foreign account (`other@notice-email-delivery.test`).
3. Using the authenticated Playwright sessions (`owner`, `billing`, `support`), invites a Licensing Manager, publishes a local trial policy and multi-shop plan (`12,000` paise, 3 included shops), creates a separate fresh billing account with two newly created and consent-affiliated shops, and completes a full-price quote → acceptance → simulator capture → server verification (`Verified / Fulfilled`). The earlier NoticeEmailDelivery priced term (`149,900` paise, no verified payment) remains a zero-receipt control.
4. Opens `/reports/money` in the Billing browser: confirms `₹120.00 · 1 recorded`, `2 shops`, `₹120.00` net, `Unavailable` bank settlement, and zero receipts on the NoticeEmailDelivery control account.
5. Opens `/attention/finance`: confirms `invoiceIssuancePolicy = NotConfigured (null)` and `MissingInvoice` status `TargetNotConfigured`, focuses the `MissingInvoice` link and presses `Enter` to open `/payments/documents?account=...&order=...` for the exact order.
6. Verifies the Support session receives `403` on `/api/admin/reports/money`, `/api/admin/attention/finance`, and `/api/admin/accounts/{account}/orders/{order}/billing-documents`, and renders `money-denied` with zero summary rows.
7. Before guarded `compose down --volumes --rmi local`, `notice-email-delivery/demo.sh` queries `intelibill_licensing_dev` independently, writes `compose/operations-reconciliation-operator.json` and `compose/operations-reconciliation-postgres.tsv`, and fails on any missing row, amount/shop mismatch, wrong provider pin (`development-simulator`/`Development`), missing confirmation, or non-zero control receipts.

## Ten-Story Evidence Index

| Story | Observable evidence sources | Category |
| --- | --- | --- |
| 1 · Billing Owner | `LicenceNoticePlanningTests` (`TrialThresholdsUnlock`, `PaidMonthlyAndGrace`, `LatePassShortened`, `ConcurrentPlannersRetain`, `LicenseNoticesContract`), `NoticeEmailDeliveryTests.ShippingEmailCopy`, Compose Hindi owner capture (`owner@notice-email-delivery.test`). | Existing slice + Compose |
| 2 · Billing Manager | `LicenceNoticePlanningBrowserTests.MerchantNoticesFollowLiveShopAndBillingAuthority`, `NoticeEmailDeliveryTests.OnlyCurrentlyAuthorizedMailboxReceivesItsAudienceTemplate`, Compose manager (`manager@notice-email-delivery.test`), opt-in Bengali contact (`contact@notice-email-delivery.test`), and zero foreign mail (`other@notice-email-delivery.test`). | Existing slice + live browser + Compose |
| 3 · Shop staff | `LicenceNoticePlanningBrowserTests.MerchantNoticesFollowLiveShopAndBillingAuthority`, merchant BillingNavigation release audit (`billing-navigation.spec.ts` staff matrix), Compose zero staff mail (`staff@notice-email-delivery.test`) and Tamil non-billing shop-owner notice (`shop@notice-email-delivery.test`). | Existing slice + routed release + live browser + Compose |
| 4 · Obsolete notices | `OperationsReconciliationTests.RenewalReconcilesNoticeDeliveryAndCurrentAccess`, `ReminderSuppressionTests` (closed scope, replaced term, shortened paid term, negotiated agreement, suspension), `ReminderSuppressionBrowserTests.OperatorSeesWhyAReminderWasSuppressed`. | New composed + existing slice + live browser |
| 5 · Support | `AccessTimelineTests.WireContract`, `AccessTimelineBrowserTests.OperatorTimelineExplainsAccessAndPropagation`, `OperationsReconciliationTests.RenewalReconcilesNoticeDeliveryAndCurrentAccess` provider overview check. | New composed + existing slice + live browser |
| 6 · Finance | `OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention`, `MoneyReportingTests` (`VerifiedPackageCountsOnce`, `UnpaidOrdersFollow`, `PagesReconcile`, `ContractSample`), admin release `billing-money-report.spec.ts`, Compose `/reports/money` + `operations-reconciliation-postgres.tsv`. | New composed + existing slice + routed release + Compose |
| 7 · Unresolved work | `OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention`, `FinanceAttentionTests` (`UnknownCaptureFollows`, `RefundFollows`, `MissingInvoiceUses`, `ContractSample`), `AccessAttentionTests` (`EndingExceptionsAndCapacityOpenTheirOwningWorkflow`, `DeliveryAndRecovery`, `ContractSample`), admin release `finance-attention.spec.ts`. | New composed + existing slice + routed release |
| 8 · Security | `AccessAttentionBrowserTests.OperatorOpensAuthorizedAccessAttention`, `AccessTimelineBrowserTests.OperatorTimelineExplainsAccessAndPropagation` (saved vs acknowledged restriction revision, last contact, known permit window vs unavailable observation). | Existing slice + live browser |
| 9 · Authorized action | `OperationsReconciliationTests.ConfirmedRefundReconcilesMoneyAndAttention` (authorized reads + `401` revoked session vs `403` Support denial), Compose keyboard Missing Invoice -> `/payments/documents` + Support `403`, `AccessAttentionBrowserTests.OperatorOpensAuthorizedAccessAttention`. | New composed + live browser + Compose |
| 10 · Accessibility & localization | Merchant i18n/status Vitest specs + `audit:ui:release billing-navigation.spec.ts` (36 cases across 9 locales at 320/1440 px), Admin i18n/P07 Vitest specs + `audit:release billing-navigation.spec.ts billing-money-report.spec.ts finance-attention.spec.ts` (27 BillingNavigation cases + money/attention checks), plus live API browser facts. | Routed release + unit + live browser |

## Independent PostgreSQL Reconciliation Queries

Fixture-owner queries used to reconcile receipts, distinct covered shops, and confirmed refunds independently of report endpoints:

```sql
-- Verified payment sum (counted once per receipt) and distinct covered shops per order:
SELECT
    (SELECT COALESCE(SUM(v.amount_paise), 0)::bigint
     FROM public.verified_payments v
     WHERE v.account_id = $1 AND v.order_id = $2) AS verified_gross_paise,
    (SELECT COUNT(DISTINCT s.shop_id)::bigint
     FROM public.payment_fulfilment_shops s
     WHERE s.account_id = $1 AND s.order_id = $2) AS distinct_covered_shops;

-- Confirmed refunds matched to the first Confirmed observation by observation_id in [from, to):
WITH first_confirmed AS (
    SELECT DISTINCT ON (o.reservation_id)
        o.reservation_id,
        o.observed_at
    FROM public.refund_observations o
    WHERE o.outcome = 'Confirmed'
    ORDER BY o.reservation_id, o.observation_id
)
SELECT COALESCE(SUM(a.amount_paise), 0)::bigint AS confirmed_refunds_paise
FROM public.refund_approvals a
JOIN first_confirmed c ON c.reservation_id = a.reservation_id
WHERE a.account_id = $1
  AND c.observed_at >= $2
  AND c.observed_at < $3;
```

## Required Verification Command Matrix (Run Once Against Committed HEAD)

```bash
# 1. Merchant web i18n (9 locales) and billing notice/status specs
(cd src/frontend/intelibill && bun run test --run src/app/core/i18n src/app/features/billing/status/license-notice.component.spec.ts src/app/features/billing/status/subscription-status-page.component.spec.ts)

# 2. Admin web i18n and P07 notification/overview/report/attention specs
(cd src/frontend/licensing && bun run test --watch=false --include src/app/core/i18n/admin-i18n.spec.ts --include src/app/features/notifications/notification-preview.component.spec.ts --include src/app/features/overview/account-timeline-page.component.spec.ts --include src/app/features/reports/billing-money-report-page.component.spec.ts --include src/app/features/attention/finance-attention-page.component.spec.ts --include src/app/features/attention/access-attention-page.component.spec.ts)

# 3. Merchant web production build + BillingNavigation accessibility/localization release audit
(cd src/frontend/intelibill && bun run build && bun run audit:ui:release billing-navigation.spec.ts)

# 4. Admin web production build + BillingNavigation/money/attention release audit
(cd src/frontend/licensing && bun run audit:release billing-navigation.spec.ts billing-money-report.spec.ts finance-attention.spec.ts)

# 5. Real PostgreSQL + Mailpit + local simulator integration matrix (new OperationsReconciliationTests + LicenceNoticePlanning–AccessAttention proofs)
scripts/dev/test-integration.sh --licensing --filter 'FullyQualifiedName~OperationsReconciliationTests|FullyQualifiedName~LicenceNoticePlanningTests.TrialThresholdsUnlock|FullyQualifiedName~LicenceNoticePlanningTests.PaidMonthlyAndGrace|FullyQualifiedName~LicenceNoticePlanningTests.LatePassShortened|FullyQualifiedName~LicenceNoticePlanningTests.ConcurrentPlannersRetain|FullyQualifiedName~LicenceNoticePlanningTests.LicenseNoticesContract|FullyQualifiedName~NoticeEmailDeliveryTests.OnlyCurrentlyAuthorizedMailboxReceivesItsAudienceTemplate|FullyQualifiedName~NoticeEmailDeliveryTests.PooledCloneHasOnly|FullyQualifiedName~NoticeEmailDeliveryTests.IndependentReplicaFences|FullyQualifiedName~NoticeEmailDeliveryTests.ShippingEmailCopy|FullyQualifiedName~ReminderSuppressionTests.SupersededReminderNeverReachesSmtpForClosedScope|FullyQualifiedName~ReminderSuppressionTests.SupersededReminderNeverReachesSmtpForReplacedTermOnly|FullyQualifiedName~ReminderSuppressionTests.DeliversOnlyTheCurrentThresholdAndGuidanceForShortenedPaidTerm|FullyQualifiedName~ReminderSuppressionTests.DeliversOnlyTheCurrentThresholdAndGuidanceForNegotiatedAgreement|FullyQualifiedName~ReminderSuppressionTests.DeliversOnlyTheCurrentThresholdAndGuidanceOnSuspension|FullyQualifiedName~AccessTimelineTests.WireContract|FullyQualifiedName~MoneyReportingTests.VerifiedPackageCountsOnce|FullyQualifiedName~MoneyReportingTests.UnpaidOrdersFollow|FullyQualifiedName~MoneyReportingTests.PagesReconcile|FullyQualifiedName~MoneyReportingTests.ContractSample|FullyQualifiedName~FinanceAttentionTests.UnknownCaptureFollows|FullyQualifiedName~FinanceAttentionTests.RefundFollows|FullyQualifiedName~FinanceAttentionTests.MissingInvoiceUses|FullyQualifiedName~FinanceAttentionTests.ContractSample|FullyQualifiedName~AccessAttentionTests.EndingExceptionsAndCapacityOpenTheirOwningWorkflow|FullyQualifiedName~AccessAttentionTests.DeliveryAndRecovery|FullyQualifiedName~AccessAttentionTests.ContractSample' --results-directory "${OPERATIONS_RECONCILIATION_EVIDENCE_DIR:?}/postgres" --logger 'trx;LogFileName=operations-reconciliation.trx'

# 6. Four live loopback browser facts (must report 4 passed, 0 skipped)
LICENCE_NOTICE_PLANNING_RUN_BROWSER=1 MANUAL_PAYMENT_RUN_BROWSER=1 LICENCE_NOTICE_PLANNING_EVIDENCE_DIR="${OPERATIONS_RECONCILIATION_EVIDENCE_DIR:?}/merchant" REMINDER_SUPPRESSION_EVIDENCE_DIR="$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/suppression" ACCESS_TIMELINE_EVIDENCE_DIR="$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/timeline" ACCESS_ATTENTION_EVIDENCE_DIR="$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/operator" scripts/dev/test-integration.sh --licensing --filter 'FullyQualifiedName~LicenceNoticePlanningBrowserTests.MerchantNoticesFollowLiveShopAndBillingAuthority|FullyQualifiedName~ReminderSuppressionBrowserTests.OperatorSeesWhyAReminderWasSuppressed|FullyQualifiedName~AccessTimelineBrowserTests.OperatorTimelineExplainsAccessAndPropagation|FullyQualifiedName~AccessAttentionBrowserTests.OperatorOpensAuthorizedAccessAttention' --results-directory "$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/live" --logger 'trx;LogFileName=operations-reconciliation-browser.trx'

# 7. Guarded full-stack Compose acceptance (NoticeEmailDelivery + OperationsReconciliation checkout, report, Missing Invoice, SQL reconciliation, cleanup)
OPERATIONS_RECONCILIATION_COMPOSE=1 NOTICE_EMAIL_DELIVERY_EVIDENCE_DIR="${OPERATIONS_RECONCILIATION_EVIDENCE_DIR:?}/compose" bash tests/backend/licensing/acceptance/run-notice-email-delivery-stack.sh
```

After all 7 checks pass against the committed `HEAD`, complete **OPERATIONS-RECONCILIATION-PR-EVIDENCE** by copying Playwright release artifacts (`merchant-release/`, `admin-release/`), cross-checking all ten stories against the captured `.trx`, JSON, TSV, and screenshot artifacts, and writing `$OPERATIONS_RECONCILIATION_EVIDENCE_DIR/pr-handoff.md`.

## Explicit Launch Gates and Human Operational Inputs (Not Enabled, Not Inferred)

Completing OperationsReconciliation does **not** authorize live customer email delivery, live payment collection, bank settlement reporting, or production enforcement. The following human operational inputs remain explicit launch gates:

1. **Verified sender identity (`BillingEmail:FromEmail` / domain)**: human-verified production sending domain with SPF/DKIM/DMARC alignment. All acceptance tests use synthetic `billing@example.test` / `billing@intelibill.test` only.
2. **Monitored support / Reply-To mailbox (`BillingEmail:SupportEmail`)**: human-monitored customer billing support mailbox. Fixtures use `billing-support@example.test` / `support@intelibill.test`.
3. **Authenticated TLS SMTP relay & secret custody**: production SMTP host, TLS verification, credentials, and key custody supplied externally. Local Mailpit (`AdminMail:LocalCapture=true`) is permitted only in Development/Testing and never validates real external delivery.
4. **Published accounting-invoice issuance target (`Reporting:InvoiceIssuanceTarget`)**: explicit operational SLA duration for marking missing accounting invoices `Due`. Unset or invalid configuration stays explicit (`NotConfigured`/`TargetNotConfigured` or `Invalid`/`TargetInvalid`); any duration set in unit/integration tests (`1.00:00:00`, `01:00:00`, `00:00:00`) is a fixture only.
5. **Bank settlement evidence source**: no bank settlement feed is connected in this release; `bankSettlement` remains `Unavailable` with `amountPaise = null` regardless of gateway capture.
6. **Separate delivery and production activation authorization**: enabling real-recipient email delivery, live Razorpay accounts/webhooks, and production licence enforcement each require explicit separate rollout authorization outside P07.
