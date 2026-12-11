import { requiredValue } from './required-value';
import { randomUUID } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { request as httpsRequest } from 'node:https';
import { join } from 'node:path';
import { expect, type Browser, type Page } from '@playwright/test';
import { otp } from './admin-recovery-fixture';
import { origin, required, scratch, type Account } from './foundation-authority-provider';

interface CreatedShopScope {
  readonly accessToken: string;
  readonly activeShopId: string | null;
}

interface CheckoutQuote {
  readonly orderId: string;
  readonly amountPaise: number;
  readonly currency: string;
  readonly revision: number;
  readonly snapshotHash: string;
  readonly customerTermsVersion: string;
  readonly refundPolicyVersion: string;
}

interface PurchaseResult {
  readonly accountId: string;
  readonly shopIds: readonly string[];
  readonly planVersionId: string;
  readonly orderId: string;
  readonly attemptId: string;
  readonly termId: string;
  readonly amountPaise: number;
}

interface MoneyReportResponse {
  readonly summary: {
    readonly verifiedGross: { readonly amountPaise: string; readonly count: number };
    readonly confirmedRefunds: { readonly amountPaise: string; readonly count: number };
    readonly netConfirmed: { readonly amountPaise: string };
    readonly bankSettlement: { readonly status: string; readonly amountPaise: string | null; readonly reason: string };
  };
  readonly items: readonly {
    readonly factKind: string;
    readonly accountId: string;
    readonly orderId: string;
    readonly shopCount: number;
  }[];
}

interface AttentionResponse {
  readonly invoiceIssuancePolicy: { readonly status: string; readonly targetDuration: string | null };
  readonly items: readonly {
    readonly itemKind: string;
    readonly orderId: string | null;
    readonly status: string;
    readonly dueAt: string | null;
  }[];
}

export interface OperationsReconciliationComposeContext {
  readonly browser: Browser;
  readonly owner: Page;
  readonly billing: Page;
  readonly support: Page;
  readonly controlAccount: string;
  readonly inviteRole: (owner: Page, operator: Page, role: 'Licensing Manager') => Promise<Account>;
}

const caCert = () => readFileSync(join(scratch, 'ca.crt'));

function merchantRequest<T>(
  path: string,
  method: 'GET' | 'POST',
  token?: string,
  payload?: unknown,
): Promise<{ status: number; body: T }> {
  const url = new URL(path, required('NOTICE_EMAIL_DELIVERY_MERCHANT'));
  const bodyText = payload === undefined ? undefined : JSON.stringify(payload);
  const headers: Record<string, string> = {};
  if (token) headers['Authorization'] = `Bearer ${token}`;
  if (bodyText !== undefined) {
    headers['Content-Type'] = 'application/json';
    headers['Content-Length'] = Buffer.byteLength(bodyText).toString();
  }
  return new Promise((resolve, reject) => {
    const req = httpsRequest(url, { method, headers, ca: caCert() }, res => {
      const chunks: Buffer[] = [];
      res.on('data', chunk => chunks.push(Buffer.from(chunk)));
      res.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8');
        resolve({ status: res.statusCode ?? 0, body: text.length > 0 ? (JSON.parse(text) as T) : (undefined as T) });
      });
    });
    req.on('error', reject);
    if (bodyText !== undefined) req.write(bodyText);
    req.end();
  });
}

async function adminHeaders(page: Page): Promise<Record<string, string>> {
  const res = await page.request.get(`${origin}/api/admin/auth/sign-in/context`);
  expect(res.status()).toBe(200);
  const body = (await res.json()) as { requestToken: string };
  return { Origin: origin, 'X-Admin-CSRF': body.requestToken };
}

async function publishLocalMultiShopPlan(manager: Page, account: Account): Promise<string> {
  const trialDraft = await manager.request.put(`${origin}/api/admin/trial-policy/draft`, {
    headers: await adminHeaders(manager),
    data: { expectedVersion: 0, activeMemberCap: 5, maxConcurrentTrialShops: 2, trialTermsVersion: 'trial-local-1' },
  });
  expect(trialDraft.status()).toBe(201);
  const trialVersionId = ((await trialDraft.json()) as { draft: { versionId: string } }).draft.versionId;
  await publishVersion(manager, account, `/api/admin/trial-policy/versions/${trialVersionId}`, 1);

  const planId = randomUUID();
  const planDraft = await manager.request.put(`${origin}/api/admin/plans/${planId}/draft`, {
    headers: await adminHeaders(manager),
    data: {
      expectedVersion: 0, kind: 'multi-shop', name: 'Local growth', monthlyPricePaise: 12000, annualPricePaise: 120000,
      includedShops: 3, membersPerShop: 5, extraShopsOffered: true, extraShopMonthlyPricePaise: 15000,
      extraShopAnnualPricePaise: 150000, customerTermsVersion: 'customer-local-1', refundPolicyVersion: 'refund-local-1',
    },
  });
  expect(planDraft.status()).toBe(201);
  const planVersionId = ((await planDraft.json()) as { draft: { versionId: string } }).draft.versionId;
  await publishVersion(manager, account, `/api/admin/plans/${planId}/versions/${planVersionId}`, 1, trialVersionId);
  return planVersionId;
}

async function publishVersion(
  manager: Page,
  account: Account,
  path: string,
  expectedVersion: number,
  trialPolicyVersionId?: string,
): Promise<void> {
  const preview = await manager.request.post(`${origin}${path}/publish-preview`, {
    headers: await adminHeaders(manager),
    data: {
      operationKey: randomUUID(), expectedVersion, trialPolicyVersionId: trialPolicyVersionId ?? null, reason: 'Local verification',
    },
  });
  expect(preview.status()).toBe(200);
  const prepared = (await preview.json()) as { operationKey: string; expectedVersion: number; snapshotHash: string };
  const step = Math.max(account.step + 1, Math.floor(Date.now() / 30_000));
  await expect.poll(() => Math.floor(Date.now() / 30_000) + 1, { timeout: 35_000 }).toBeGreaterThanOrEqual(step);
  account.step = step;
  const publish = await manager.request.post(`${origin}${path}/publish`, {
    headers: await adminHeaders(manager),
    data: {
      operationKey: prepared.operationKey,
      expectedVersion: prepared.expectedVersion,
      snapshotHash: prepared.snapshotHash,
      confirmed: true,
      otp: otp(account.seed, step),
    },
  });
  expect(publish.status()).toBe(200);
}

async function createAndAffiliateShops(
  token: string,
  accountId: string,
): Promise<{ readonly shopIds: readonly string[]; readonly accessToken: string }> {
  const names = ['OperationsReconciliation Compose North', 'OperationsReconciliation Compose South'];
  let currentToken = token;
  const shopIds: string[] = [];
  for (const name of names) {
    const created = await merchantRequest<CreatedShopScope>('/api/shops', 'POST', currentToken, {
      name, address: '42 MG Road', city: 'Bengaluru', state: 'Karnataka', pincode: '560001',
      taxProfile: { stateCode: '29', taxRegime: 'Unregistered', eInvoiceStatus: 'BelowThreshold', invoiceSeriesCode: 'A' },
    });
    expect(created.status).toBe(200);
    expect(Boolean(created.body.activeShopId)).toBe(true);
    currentToken = created.body.accessToken;
    const shopId = requiredValue(created.body.activeShopId);
    await affiliateShop(currentToken, accountId, shopId);
    shopIds.push(shopId);
  }
  return { shopIds, accessToken: currentToken };
}

async function affiliateShop(token: string, accountId: string, shopId: string): Promise<void> {
  const requested = await merchantRequest<{ requestId: string }>(
    `/api/billing/accounts/${accountId}/affiliations`, 'POST', token,
    { operationKey: randomUUID(), shopId, withoutCoverage: true, termId: null },
  );
  expect(requested.status === 200 || requested.status === 201).toBe(true);
  const consentPath = `/api/billing/accounts/${accountId}/affiliations/${shopId}/${requested.body.requestId}/consent`;
  expect((await merchantRequest<unknown>(`${consentPath}/grant`, 'POST', token, { operationKey: randomUUID() })).status).toBe(200);
  expect((await merchantRequest<unknown>(`${consentPath}/accept`, 'POST', token, { operationKey: randomUUID() })).status).toBe(200);
  await expect.poll(async () => {
    const poll = await merchantRequest<{ status: string }>(consentPath, 'GET', token);
    return poll.status === 200 ? poll.body.status : `http-${poll.status}`;
  }, { timeout: 30_000 }).toBe('Applied');
}

async function executeSimulatorCheckout(
  token: string,
  accountId: string,
  planVersionId: string,
  shopIds: readonly string[],
): Promise<PurchaseResult> {
  const ordersPath = `/api/billing/accounts/${accountId}/orders`;
  const quoted = await merchantRequest<CheckoutQuote>(ordersPath, 'POST', token, {
    operationKey: randomUUID(), planVersionId, period: 'Month', shopIds, extraShops: 0, expectedRevision: 1,
  });
  expect(quoted.status).toBe(201);
  const q = quoted.body;
  const accepted = await merchantRequest<CheckoutQuote>(`${ordersPath}/${q.orderId}/accept`, 'POST', token, {
    operationKey: randomUUID(), expectedRevision: q.revision, snapshotHash: q.snapshotHash,
    customerTermsVersion: q.customerTermsVersion, refundPolicyVersion: q.refundPolicyVersion, confirmed: true,
  });
  expect(accepted.status).toBe(200);
  const attemptsPath = `${ordersPath}/${q.orderId}/payment/attempts`;
  const attempt = await merchantRequest<{ attemptId: string }>(attemptsPath, 'POST', token, {
    operationKey: randomUUID(), expectedRevision: accepted.body.revision, snapshotHash: accepted.body.snapshotHash,
  });
  expect(attempt.status).toBe(201);
  const attemptId = attempt.body.attemptId;
  expect((await merchantRequest<unknown>(`${attemptsPath}/${attemptId}/simulator/capture`, 'POST', token, { outcome: 'Captured' })).status)
    .toBe(200);
  const verified = await merchantRequest<{ payment: string; fulfilment: string; termId: string }>(
    `${attemptsPath}/${attemptId}/verify`, 'POST', token, { launcherOutcome: null },
  );
  expect(verified.status).toBe(200);
  expect(verified.body.payment).toBe('Verified');
  expect(verified.body.fulfilment).toBe('Fulfilled');
  return { accountId, shopIds, planVersionId, orderId: q.orderId, attemptId, termId: verified.body.termId, amountPaise: q.amountPaise };
}

async function purchaseTwoShopPackage(planVersionId: string, controlAccount: string): Promise<PurchaseResult> {
  const merchantPassword = readFileSync(join(scratch, 'password'), 'utf8').trim();
  const login = await merchantRequest<{ accessToken: string }>('/api/auth/login', 'POST', undefined, {
    identifier: 'owner@notice-email-delivery.test', password: merchantPassword,
  });
  expect(login.status).toBe(200);
  const token = login.body.accessToken;
  const created = await merchantRequest<{ accountId: string }>('/api/billing/accounts', 'POST', token, {
    operationKey: randomUUID(), name: 'OperationsReconciliation Compose Multi-Shop',
  });
  expect(created.status).toBe(201);
  expect(created.body.accountId).not.toBe(controlAccount);
  const { shopIds, accessToken } = await createAndAffiliateShops(token, created.body.accountId);
  return executeSimulatorCheckout(accessToken, created.body.accountId, planVersionId, shopIds);
}

async function verifyMoneyReport(billing: Page, purchase: PurchaseResult, controlAccount: string) {
  await billing.getByTestId('provider-notifications-locale').selectOption('en-IN');
  await billing.setViewportSize({ width: 1440, height: 900 });
  const wait = billing.waitForResponse(r => new URL(r.url()).pathname === '/api/admin/reports/money' && r.request().method() === 'GET');
  await billing.goto(`${origin}/reports/money`);
  const response = await wait;
  expect(response.status()).toBe(200);
  const moneyUrl = new URL(response.url());
  const report = (await response.json()) as MoneyReportResponse;
  expect(report.summary.verifiedGross).toEqual({ amountPaise: String(purchase.amountPaise), count: 1 });
  expect(report.summary.confirmedRefunds).toEqual({ amountPaise: '0', count: 0 });
  expect(report.summary.netConfirmed).toEqual({ amountPaise: String(purchase.amountPaise) });
  expect(report.summary.bankSettlement).toEqual({
    status: 'Unavailable',
    amountPaise: null,
    reason: 'NoSettlementEvidence',
  });
  const receipt = report.items.find(row =>
    row.factKind === 'Receipt' && row.accountId === purchase.accountId && row.orderId === purchase.orderId);
  expect(receipt?.shopCount).toBe(2);

  await expect(billing.getByTestId('money-gross')).toContainText('₹120.00 · 1 recorded');
  await expect(billing.getByTestId('money-net')).toContainText('₹120.00');
  await expect(billing.getByTestId('money-settlement')).toContainText('Unavailable');
  await expect(billing.getByTestId('money-row')).toHaveCount(1);
  await expect(billing.getByTestId('money-row').first()).toContainText('2 shops');

  const controlQuery = new URLSearchParams(moneyUrl.searchParams);
  controlQuery.set('accountId', controlAccount);
  const controlRes = await billing.request.get(`${origin}/api/admin/reports/money?${controlQuery.toString()}`);
  expect(controlRes.status()).toBe(200);
  const controlReport = (await controlRes.json()) as MoneyReportResponse;
  expect(controlReport.summary.verifiedGross).toEqual({ amountPaise: '0', count: 0 });
  expect(controlReport.items).toHaveLength(0);
  return { moneyUrl, report, controlReport, coveredShopCount: requiredValue(receipt).shopCount };
}

async function verifyMissingInvoiceNavigation(billing: Page, purchase: PurchaseResult) {
  const wait = billing.waitForResponse(r =>
    new URL(r.url()).pathname === '/api/admin/attention/finance' && r.request().method() === 'GET');
  await billing.goto(`${origin}/attention/finance`);
  const response = await wait;
  expect(response.status()).toBe(200);
  const attention = (await response.json()) as AttentionResponse;
  expect(attention.invoiceIssuancePolicy).toEqual({ status: 'NotConfigured', targetDuration: null });
  const missing = attention.items.find(item => item.itemKind === 'MissingInvoice' && item.orderId === purchase.orderId);
  expect(missing?.status).toBe('TargetNotConfigured');
  expect(missing?.dueAt).toBeNull();
  await expect(billing.getByTestId('attention-policy-gap')).toBeVisible();

  const link = billing.locator('[data-testid="attention-row"][data-kind="MissingInvoice"] [data-testid="attention-action"]').first();
  await link.focus();
  await expect(link).toBeFocused();
  await billing.keyboard.press('Enter');
  await expect(billing).toHaveURL(`${origin}/payments/documents?account=${purchase.accountId}&order=${purchase.orderId}`);
  await expect(billing.locator('body')).toContainText('Local growth');
  return {
    policyStatus: attention.invoiceIssuancePolicy.status,
    missingStatus: requiredValue(missing).status,
    missingOrderId: requiredValue(missing).orderId
  };
}

async function verifySupportDenied(support: Page, moneySearch: string, purchase: PurchaseResult) {
  const money = await support.request.get(`${origin}/api/admin/reports/money${moneySearch}`);
  const attention = await support.request.get(`${origin}/api/admin/attention/finance`);
  const docs = await support.request.get(
    `${origin}/api/admin/accounts/${purchase.accountId}/orders/${purchase.orderId}/billing-documents`,
  );
  expect(money.status()).toBe(403);
  expect(attention.status()).toBe(403);
  expect(docs.status()).toBe(403);
  await support.goto(`${origin}/reports/money`);
  await expect(support.getByTestId('money-denied')).toBeVisible();
  await expect(support.getByTestId('money-summary')).toHaveCount(0);
  return { money: money.status(), attention: attention.status(), docs: docs.status() };
}

export async function runP0709OperatorCheckout(ctx: OperationsReconciliationComposeContext): Promise<void> {
  const manager = await ctx.browser.newPage();
  let planVersionId: string;
  try {
    const account = await ctx.inviteRole(ctx.owner, manager, 'Licensing Manager');
    planVersionId = await publishLocalMultiShopPlan(manager, account);
  } finally {
    await manager.close();
  }

  const purchase = await purchaseTwoShopPackage(planVersionId, ctx.controlAccount);
  const money = await verifyMoneyReport(ctx.billing, purchase, ctx.controlAccount);
  const invoice = await verifyMissingInvoiceNavigation(ctx.billing, purchase);
  const denied = await verifySupportDenied(ctx.support, money.moneyUrl.search, purchase);
  const observation = {
    accountId: purchase.accountId,
    zeroReceiptControlAccountId: ctx.controlAccount,
    shopIds: purchase.shopIds,
    planVersionId: purchase.planVersionId,
    orderId: purchase.orderId,
    attemptId: purchase.attemptId,
    termId: purchase.termId,
    verifiedGrossPaise: money.report.summary.verifiedGross.amountPaise,
    receiptCount: money.report.summary.verifiedGross.count,
    coveredShopCount: money.coveredShopCount,
    confirmedRefundsPaise: money.report.summary.confirmedRefunds.amountPaise,
    netConfirmedPaise: money.report.summary.netConfirmed.amountPaise,
    bankSettlementStatus: money.report.summary.bankSettlement.status,
    bankSettlementAmountPaise: money.report.summary.bankSettlement.amountPaise,
    controlAccountVerifiedGrossPaise: money.controlReport.summary.verifiedGross.amountPaise,
    controlAccountReceiptCount: money.controlReport.summary.verifiedGross.count,
    invoiceIssuancePolicyStatus: invoice.policyStatus,
    missingInvoiceStatus: invoice.missingStatus,
    missingInvoiceOrderId: invoice.missingOrderId,
    documentsRouteVerified: true,
    supportMoneyStatus: denied.money,
    supportAttentionStatus: denied.attention,
    supportDocumentsStatus: denied.docs,
    providerMode: 'LocalSimulator',
    environment: 'Development',
  };
  writeFileSync(
    join(required('NOTICE_EMAIL_DELIVERY_EVIDENCE_DIR'), 'operations-reconciliation-operator.json'),
    JSON.stringify(observation, null, 2) + '\n'
  );
}
