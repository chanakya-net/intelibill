import { requiredValue } from '../helpers/required-value';
import { serveChoices, selectFixture } from './record-picker-fixture';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { type Page, expect, test } from '@playwright/test';
import type {
  FinanceAttentionCounts,
  FinanceAttentionItem,
  FinanceAttentionResponse,
  InvoiceIssuancePolicy,
} from '../../src/app/features/attention/finance-attention-api.service';
import { startStaticServer } from './static-server';

// Provider session and HTTP responses below are contract-shaped fixtures derived from finance-attention-v1.json;
// the Angular bundle is the real production build. Backend integration tests independently verify PostgreSQL
// persistence, resolution and capability denial; nothing here claims live payment-provider behavior.
const contract = JSON.parse(
  readFileSync(resolve('../../../tests/contracts/licensing/finance-attention-v1.json'), 'utf-8'),
) as { sample: FinanceAttentionResponse };
const sample = contract.sample;
const unknownCapture = sample.items[0];
const unmatchedMoney = sample.items[1];
const refundAttention = sample.items[2];
const missingInvoice = sample.items[3];

type ItemKey = Pick<FinanceAttentionItem, 'sourceAt' | 'itemKind' | 'itemId'>;

interface ServedPage {
  readonly url: URL;
  readonly items: readonly FinanceAttentionItem[];
  readonly nextCursor: string | null;
}

interface Fixture {
  capabilities: string[];
  policy: InvoiceIssuancePolicy;
  items: readonly FinanceAttentionItem[];
  readonly pages: ServedPage[];
  readonly mutations: string[];
  readonly problems: string[];
}

const initialItems = buildPagedItems();

for (const width of [1440, 390]) {
  // eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
  test(`finance operator triages attention queue and opens destinations at ${width}px`, async ({ page }, info) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    const fixture: Fixture = {
      capabilities: ['billing'],
      policy: { status: 'NotConfigured', targetDuration: null },
      items: initialItems.map(item =>
        item.itemKind === 'MissingInvoice' ? { ...item, status: 'TargetNotConfigured', dueAt: null } : item,
      ),
      pages: [],
      mutations: [],
      problems: [],
    };
    try {
      await serveFixtures(page, fixture, width);
      await serveChoices(page, [refundAttention.accountId], [], true);
      await page.goto(server.origin + '/');
      await openAttentionViaKeyboard(page, server.origin, width);

      // Missing policy input is explicit, never invented, while all categories remain visible and pageable.
      await expect(page.getByTestId('attention-policy-gap')).toBeVisible();
      await expect(page.getByTestId('attention-row')).toHaveCount(25);
      await page.screenshot({ path: info.outputPath(`finance-attention-before-${width}.png`), fullPage: true });

      // Continue via keyboard across timestamp ties onto page 2.
      await page.getByTestId('attention-more').focus();
      await page.keyboard.press('Enter');
      await expect(page.getByTestId('attention-row')).toHaveCount(28);
      await expect(page.getByTestId('attention-more')).toHaveCount(0);
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);

      // Switch fixture to configured policy and narrow to the core 4 items to open all four destinations.
      fixture.policy = sample.invoiceIssuancePolicy;
      fixture.items = [...sample.items];
      await page.getByTestId('attention-refresh').click();
      await expect(page.getByTestId('attention-policy-configured')).toContainText('1 day from first payment confirmation');
      await expect(page.getByTestId('attention-row')).toHaveCount(4);

      await openAndVerifyAllFourDestinations(page, server.origin, width);

      // Simulate resolved missing invoice on return and refresh.
      fixture.items = sample.items.filter(item => item.itemId !== missingInvoice.itemId);
      await openAttentionViaKeyboard(page, server.origin, width);
      await page.getByTestId('attention-refresh').click();
      await expect(page.getByTestId('attention-row')).toHaveCount(3);
      await expect(page.getByTestId('attention-count-missing-invoice')).toContainText('0');
      await page.screenshot({ path: info.outputPath(`finance-attention-after-${width}.png`), fullPage: true });

      // Filter by kind and account.
      await page.getByTestId('attention-kind-RefundAttention').click();
      await expect(page.getByTestId('attention-row')).toHaveCount(1);
      await selectFixture(page.getByLabel('Account (optional)'), refundAttention.accountId);
      await page.getByTestId('attention-apply').click();
      await expect(page.getByTestId('attention-row')).toHaveCount(1);
      expect(requiredValue(fixture.pages.at(-1)).url.searchParams.get('accountId')).toBe(refundAttention.accountId);
      expect(requiredValue(fixture.pages.at(-1)).url.searchParams.get('kind')).toBe('RefundAttention');

      // Switch locale to Hindi and check visible translation + zero overflow.
      await page.getByTestId('console-language').click();
      await page.locator('.adm-lang-option[data-lang="hi-IN"]').click();
      await expect(page.getByRole('heading', { level: 1, name: 'वित्त ध्यान सूची' })).toBeVisible();
      if (width <= 960) await page.locator('.adm-menu-toggle').click();
      const queueLink = page.getByRole('navigation', { name: 'कंसोल अनुभाग' }).getByRole('link', { name: 'कार्य कतार' });
      await expect(queueLink).toHaveAttribute('href', '/attention/finance');
      await expect(queueLink).toHaveAttribute('aria-current', 'location');
      if (width <= 960) await page.keyboard.press('Escape');
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      await page.screenshot({ path: info.outputPath(`finance-attention-hindi-${width}.png`), fullPage: true });
      await page.getByTestId('console-language').click();
      await page.locator('.adm-lang-option[data-lang="en-IN"]').click();

      // Losing Billing clears rows and action links without fetching finance facts.
      fixture.capabilities = ['support'];
      const callsBefore = fixture.pages.length;
      await page.reload();
      await expect(page.getByTestId('attention-denied')).toContainText('Only Billing administrators');
      await expect(page.getByTestId('attention-row')).toHaveCount(0);
      await expect(page.getByTestId('attention-action')).toHaveCount(0);
      expect(fixture.pages.length).toBe(callsBefore);
      if (width <= 960) await page.getByRole('button', { name: 'Open navigation' }).click();
      const nav = page.getByRole('navigation', { name: 'Console sections' });
      await expect(nav.getByRole('link', { name: 'Work queue' })).toHaveAttribute('href', '/attention/access');

      expect(fixture.mutations).toEqual([]);
      expect(fixture.problems).toEqual([]);
    } finally {
      await server.close();
    }
  });
}

function buildPagedItems(): readonly FinanceAttentionItem[] {
  const tiedAt = '2028-02-01T04:29:00+00:00';
  const extras: FinanceAttentionItem[] = Array.from({ length: 24 }, (_, index) => {
    const seq = String(index + 10).padStart(12, '0');
    const id = `aa000000-0000-4000-8000-${seq}`;
    return {
      ...missingInvoice,
      itemId: id,
      orderId: id,
      accountId: `ab000000-0000-4000-8000-${seq}`,
      sourceAt: tiedAt,
      dueAt: '2028-02-02T04:29:00+00:00',
      action: { ...missingInvoice.action, accountId: `ab000000-0000-4000-8000-${seq}`, orderId: id },
    };
  });
  return [...sample.items, ...extras].sort(compareItems);
}

function compareItems(left: ItemKey, right: ItemKey): number {
  const time = Date.parse(right.sourceAt) - Date.parse(left.sourceAt);
  if (time !== 0) return time;
  if (left.itemKind !== right.itemKind) return right.itemKind > left.itemKind ? 1 : -1;
  if (left.itemId !== right.itemId) return right.itemId > left.itemId ? 1 : -1;
  return 0;
}

function seekKey(item: ItemKey): string {
  return `${item.sourceAt}|${item.itemKind}|${item.itemId}`;
}

function parseSeekKey(cursor: string): ItemKey {
  const [sourceAt, itemKind, itemId] = cursor.split('|');
  return { sourceAt, itemKind: itemKind as FinanceAttentionItem['itemKind'], itemId };
}

function summarizeCounts(items: readonly FinanceAttentionItem[]): FinanceAttentionCounts {
  return {
    total: items.length,
    unknownCapture: items.filter(item => item.itemKind === 'UnknownCapture').length,
    unmatchedMoney: items.filter(item => item.itemKind === 'UnmatchedMoney').length,
    refundAttention: items.filter(item => item.itemKind === 'RefundAttention').length,
    missingInvoice: items.filter(item => item.itemKind === 'MissingInvoice').length,
  };
}

function serveAttentionPage(fixture: Fixture, url: URL): FinanceAttentionResponse {
  const accountId = url.searchParams.get('accountId');
  const kind = url.searchParams.get('kind') as FinanceAttentionItem['itemKind'] | null;
  const limit = Number(url.searchParams.get('limit') ?? '50');
  const after = url.searchParams.get('after');
  const filtered = fixture.items
    .filter(item => (!accountId || item.accountId === accountId) && (!kind || item.itemKind === kind))
    .sort(compareItems);
  const remaining = after ? filtered.filter(row => compareItems(parseSeekKey(after), row) < 0) : filtered;
  const items = remaining.slice(0, limit);
  const nextCursor = remaining.length > limit ? seekKey(items[items.length - 1]) : null;
  return {
    schemaVersion: 1,
    scope: accountId ? 'Account' : 'Provider',
    accountId,
    kind,
    evaluatedAt: sample.evaluatedAt,
    invoiceIssuancePolicy: fixture.policy,
    counts: summarizeCounts(filtered),
    items,
    nextCursor,
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep route registration order and per-test closure state intact.
async function serveFixtures(page: Page, fixture: Fixture, width: number) {
  page.on('console', message => {
    if (message.type() === 'error') {
      fixture.problems.push(message.text());
    }
  });
  page.on('pageerror', error => fixture.problems.push(error.message));
  await page.setViewportSize({ width, height: 900 });

  // eslint-disable-next-line max-lines-per-function -- Preserve request matching order and shared mock state.
  await page.route('**/api/admin/**', route => {
    const request = route.request();
    if (request.method() !== 'GET') {
      fixture.mutations.push(`${request.method()} ${request.url()}`);
      return route.fulfill({ status: 403, json: { code: 'Fixture.UnexpectedMutation' } });
    }

    const url = new URL(request.url());
    if (url.pathname === '/api/admin/auth/session') {
      return route.fulfill({
        json: {
          adminId: 'c3333333-3333-4333-8333-333333333333',
          sessionId: 'c4444444-4444-4444-8444-444444444444',
          capabilities: fixture.capabilities,
          accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
        },
      });
    }

    if (url.pathname === '/api/admin/attention/finance') {
      const body = serveAttentionPage(fixture, url);
      fixture.pages.push({ url, items: body.items, nextCursor: body.nextCursor });
      return route.fulfill({ json: body });
    }

    if (url.pathname.endsWith('/manual-payments')) {
      return route.fulfill({
        json: {
          order: {
            revision: 1, snapshotHash: 'a'.repeat(64), planName: 'Starter Monthly', period: 'Month',
            amountPaise: 12000, currency: 'INR', shopCount: 1,
            shops: [{ shopId: '10000000-0000-4000-8000-000000000001', name: 'North Branch' }], nextShop: null,
          },
          receivingAccount: null,
          status: {
            payment: 'PendingVerification',
            attemptId: unknownCapture.attemptId,
            fulfilment: 'NotFulfilled',
            access: 'NotApplicable'
          },
          onlineFundsNeedReview: false,
          receipts: [],
        },
      });
    }

    if (url.pathname.endsWith('/payment-routing')) {
      return route.fulfill({
        json: {
          schemaVersion: 1, accountId: unknownCapture.accountId, orderId: unknownCapture.orderId,
          attemptId: unknownCapture.attemptId,
          original: {
            providerId: 'development-simulator',
            providerAccountId: 'sim-a',
            environment: 'Development',
            configurationVersion: 'a/1'
          },
          currentSelection: {
            revision: 1,
            profileId: 'a',
            pin: {
              providerId: 'development-simulator',
              providerAccountId: 'sim-a',
              environment: 'Development',
              configurationVersion: 'a/1'
            }
          },
          recoveryAvailable: true, blocker: null,
        },
      });
    }

    if (url.pathname.endsWith('/payment-confirmations')) {
      return route.fulfill({ json: [] });
    }

    if (url.pathname.includes('/payment-reviews/')) {
      return route.fulfill({
        json: {
          case: {
            caseId: unmatchedMoney.caseId, orderId: unmatchedMoney.orderId, attemptId: unmatchedMoney.attemptId,
            manualReceiptId: null, inboxId: null, classification: 'Overpayment', disposition: null,
            expectedAmountPaise: 12000, expectedCurrency: 'INR', observedAmountPaise: 12500, observedCurrency: 'INR',
            providerId: 'development-simulator', receivingAccountId: 'sim-a', environment: 'Development',
            configurationVersion: 'a/1', observedAt: unmatchedMoney.sourceAt, capturedAt: unmatchedMoney.sourceAt,
            createdAt: unmatchedMoney.sourceAt,
          },
          version: 0, decision: null,
          order: { planName: 'Starter Monthly', period: 'Month', shopCount: 1 },
          shops: { items: [{ shopId: '10000000-0000-4000-8000-000000000002', name: 'Review Branch' }], nextCursor: null },
          expectedReceivingAccount: 'sim-a', expectedEnvironment: 'Development', expectedConfigurationVersion: 'a/1',
          recoverySourceHash: null, recoveryBlocker: null, recoveryStartsAt: null, recoveryEndsAt: null,
          references: {
            expectedOrder: 'dev_order_2',
            observedOrder: 'dev_order_2',
            observedPayment: 'dev_pay_2',
            verifiedAmountPaise: null,
            verifiedCurrency: null,
            verifiedAt: null
          },
        },
      });
    }

    if (url.pathname.endsWith('/refund-requests')) {
      return route.fulfill({
        json: {
          schemaVersion: 1,
          accountId: refundAttention.accountId,
          items: [
            {
              refundRequestId: refundAttention.refundRequestId,
              accountId: refundAttention.accountId,
              orderId: refundAttention.orderId,
              confirmationId: 'c1111111-1111-4111-8111-111111111111',
              actorId: 'c2222222-2222-4222-8222-222222222222',
              paymentSource: 'Online',
              status: 'Unknown',
              paymentAmountPaise: 12000,
              amountPaise: 4500,
              approvedAmountPaise: 4500,
              providerState: 'Unknown',
              accessDisposition: 'AwaitingConfirmation',
              refundReference: null,
              observationReason: 'DispatchStarted',
              lastCheckedAt: null,
              currency: 'INR',
              reason: 'Customer requested partial refund',
              requestedAt: refundAttention.sourceAt,
              providerId: 'development-simulator',
              providerAccountId: 'sim-a',
              environment: 'Development',
              configurationVersion: 'a/1',
            },
          ],
          nextCursor: null,
        },
      });
    }

    if (url.pathname.endsWith('/billing-documents')) {
      return route.fulfill({
        json: {
          schemaVersion: 1,
          accountId: missingInvoice.accountId,
          orderId: missingInvoice.orderId,
          order: {
            planName: 'Starter Monthly', period: 'Month', amountPaise: 12000, currency: 'INR',
            revision: 1, snapshotHash: 'b'.repeat(64), acceptedAt: missingInvoice.sourceAt,
          },
          paymentConfirmations: 1,
          documents: [],
        },
      });
    }

    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });
}

async function openAttentionViaKeyboard(page: Page, origin: string, width: number) {
  if (width < 900) {
    await page.getByRole('button', { name: 'Open navigation' }).click();
    // The open drawer moves focus to its close control; links are reachable only once it is open.
    await expect(page.getByRole('button', { name: 'Close navigation' })).toBeFocused();
  }
  const link = page.getByRole('navigation', { name: 'Console sections' }).getByRole('link', { name: 'Work queue' });
  await link.focus();
  await expect(link).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(origin + '/attention/finance');
  await expect(page.getByRole('heading', { level: 1, name: 'Finance attention' })).toBeVisible();
}

async function openAndVerifyAllFourDestinations(page: Page, origin: string, width: number) {
  // 1. UnknownCapture -> /payments?account=A&order=O
  await page.locator('[data-testid="attention-row"][data-kind="UnknownCapture"] [data-testid="attention-action"]').click();
  await expect(page).toHaveURL(`${origin}/payments?account=${unknownCapture.accountId}&order=${unknownCapture.orderId}`);
  await expect(page.locator('body')).toContainText('Starter Monthly');

  // 2. UnmatchedMoney -> /payments/review?account=A&case=C
  await openAttentionViaKeyboard(page, origin, width);
  await page.locator('[data-testid="attention-row"][data-kind="UnmatchedMoney"] [data-testid="attention-action"]').click();
  await expect(page).toHaveURL(`${origin}/payments/review?account=${unmatchedMoney.accountId}&case=${unmatchedMoney.caseId}`);
  await expect(page.locator('body')).toContainText('Overpayment');

  // 3. RefundAttention -> /payments/refunds/A/R/approve
  await openAttentionViaKeyboard(page, origin, width);
  await page.locator('[data-testid="attention-row"][data-kind="RefundAttention"] [data-testid="attention-action"]').click();
  await expect(page).toHaveURL(`${origin}/payments/refunds/${refundAttention.accountId}/${refundAttention.refundRequestId}/approve`);
  await expect(page.locator('body')).toContainText(requiredValue(refundAttention.refundRequestId));

  // 4. MissingInvoice -> /payments/documents?account=A&order=O
  await openAttentionViaKeyboard(page, origin, width);
  await page.locator('[data-testid="attention-row"][data-kind="MissingInvoice"] [data-testid="attention-action"]').click();
  await expect(page).toHaveURL(`${origin}/payments/documents?account=${missingInvoice.accountId}&order=${missingInvoice.orderId}`);
  await expect(page.locator('body')).toContainText('Starter Monthly');
}
