import { requiredValue } from '../helpers/required-value';
import { serveChoices, selectFixture } from './record-picker-fixture';
import {
  assertMoneyFocus, assertRefundSelection, assertSelectChevron, assertSelectForcedColors, switchReportPalette,
} from './money-palette-checks';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { type Page, expect, test } from '@playwright/test';
import type {
  BillingMoneyReport,
  MoneyFact,
  MoneyStatusTotal,
  MoneySummary,
} from '../../src/app/features/reports/billing-money-report-api.service';
import { startStaticServer } from './static-server';
import { assertConsolePalette, PALETTE_MODE_MATRIX, seedPalette } from './palette-matrix.fixture';
import { expectContrastAtLeast, hexToCssRgb } from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';

// The provider session and every HTTP answer below are fixtures shaped by the pinned v1 contract sample; the Angular
// assets are the real production build. This proves what the built report shows for those facts, not live provider
// money, and nothing here is bank settlement evidence.
const contract = JSON.parse(
  readFileSync(resolve('../../../tests/contracts/licensing/billing-money-report-v1.json'), 'utf-8'),
) as { sample: BillingMoneyReport };
const sample = contract.sample;
const receipt = sample.items[3];
const refund = sample.items[2];
const account = receipt.accountId;

type FactKey = Pick<MoneyFact, 'eventAt' | 'factKind' | 'factId'>;

interface ServedPage {
  readonly url: URL;
  readonly items: readonly MoneyFact[];
  readonly nextCursor: string | null;
}

interface Fixture {
  capabilities: string[];
  readonly pages: ServedPage[];
  readonly problems: string[];
}

const providerFacts = buildProviderFacts();
const confirmedAccountFacts: readonly MoneyFact[] = [
  { ...refund, status: 'Confirmed', eventAt: '2028-01-31T04:33:00+00:00' },
  receipt,
].sort(compareFacts);

for (const width of [1440, 390]) {
  test(`billing operator reconciles verified money at ${width}px`, async ({ page }, info) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    const fixture: Fixture = { capabilities: ['billing'], pages: [], problems: [] };
    try {
      await serveFixtures(page, fixture, width);
      await serveChoices(page, [account], [], true);
      await page.goto(server.origin + '/');
      await openReport(page, server.origin, width);
      await assertProviderSummary(page, fixture);
      await page.screenshot({ path: info.outputPath('money-report-unknown-refund.png'), fullPage: true });
      await continueAndFilterOrders(page, fixture);
      await filterToAccount(page, fixture, width);
      await page.screenshot({ path: info.outputPath('money-report-confirmed-refund.png'), fullPage: true });
      await switchLanguage(page, width);
      await page.screenshot({ path: info.outputPath('money-report-hindi.png'), fullPage: true });
      await page.getByTestId('console-language').click();
      await page.locator('.adm-lang-option[data-lang="en-IN"]').click();
      await assertDeniedWithoutBilling(page, fixture);
      expect(fixture.problems).toEqual([]);
    } finally {
      await server.close();
    }
  });
}

/** 28 contract-ordered facts: 25 non-order rows on page 1, then 3 unpaid orders on page 2 across an equal timestamp. */
function buildProviderFacts(): readonly MoneyFact[] {
  const earlierReceipts: MoneyFact[] = Array.from({ length: 23 }, (_, index) => {
    const minute = String(29 - index).padStart(2, '0');
    const seq = String(index + 1).padStart(12, '0');
    const at = `2028-01-31T04:${minute}:00+00:00`;
    return {
      ...receipt,
      factId: `9a000000-0000-4000-8000-${seq}`,
      accountId: `9b000000-0000-4000-8000-${seq}`,
      orderId: `9c000000-0000-4000-8000-${seq}`,
      eventAt: at,
      amountPaise: '10000',
      provenanceAt: at,
      shopCount: 1,
    };
  });
  const pagedOrders: MoneyFact[] = [
    { ...sample.items[0], eventAt: '2028-01-31T04:07:00+00:00' },
    { ...sample.items[1], eventAt: '2028-01-31T04:06:00+00:00' },
    {
      ...sample.items[0],
      factId: '7b8c9d0e-1f2a-4b3c-8d4e-5f6a7b8c9d03',
      accountId: '4c5d6e7f-8a9b-4c0d-8e1f-2a3b4c5d6e03',
      orderId: '7b8c9d0e-1f2a-4b3c-8d4e-5f6a7b8c9d03',
      eventAt: '2028-01-31T04:05:00+00:00',
      status: 'Expired',
      provenanceAt: '2028-01-31T04:30:00+00:00',
      expiresAt: '2028-01-31T04:30:00+00:00',
      forecastEligible: false,
    },
  ];
  return [refund, receipt, ...earlierReceipts, ...pagedOrders].sort(compareFacts);
}

/** Matches SQL `ORDER BY event_at DESC, fact_kind DESC, fact_id DESC` (Refund > Receipt > Order). */
function compareFacts(left: FactKey, right: FactKey): number {
  const time = Date.parse(right.eventAt) - Date.parse(left.eventAt);
  if (time !== 0) {
    return time;
  }
  if (left.factKind !== right.factKind) {
    return right.factKind > left.factKind ? 1 : -1;
  }
  if (left.factId !== right.factId) {
    return right.factId > left.factId ? 1 : -1;
  }
  return 0;
}

function seekKey(fact: FactKey): string {
  return `${fact.eventAt}|${fact.factKind}|${fact.factId}`;
}

function parseSeekKey(cursor: string): FactKey {
  const [eventAt, factKind, factId] = cursor.split('|');
  return { eventAt, factKind: factKind as MoneyFact['factKind'], factId };
}

function groupByStatus(facts: readonly MoneyFact[]): readonly MoneyStatusTotal[] {
  const totals = new Map<string, { count: number; amount: bigint }>();
  for (const fact of facts) {
    const entry = totals.get(fact.status) ?? { count: 0, amount: 0n };
    entry.count += 1;
    entry.amount += BigInt(fact.amountPaise);
    totals.set(fact.status, entry);
  }
  return [...totals.entries()]
    .sort(([left], [right]) => (left < right ? -1 : left > right ? 1 : 0))
    .map(([status, entry]) => ({ status, count: entry.count, amountPaise: entry.amount.toString() }));
}

function sumPaise(facts: readonly MoneyFact[]): bigint {
  return facts.reduce((total, fact) => total + BigInt(fact.amountPaise), 0n);
}

/** Derives every summary total from the exact fact list served by the fixture. */
function summarize(facts: readonly MoneyFact[]): MoneySummary {
  const receipts = facts.filter(fact => fact.factKind === 'Receipt');
  const confirmed = facts.filter(fact => fact.factKind === 'Refund' && fact.status === 'Confirmed');
  const uncertain = facts.filter(fact => fact.factKind === 'Refund' && fact.status !== 'Confirmed');
  const orders = facts.filter(fact => fact.factKind === 'Order');
  const openOrders = orders.filter(fact => fact.status === 'Open');
  const gross = sumPaise(receipts);
  const refunded = sumPaise(confirmed);
  return {
    verifiedGross: { amountPaise: gross.toString(), count: receipts.length },
    confirmedRefunds: { amountPaise: refunded.toString(), count: confirmed.length },
    netConfirmed: { amountPaise: (gross - refunded).toString() },
    bankSettlement: sample.summary.bankSettlement,
    uncertainRefunds: groupByStatus(uncertain),
    unpaidOrders: {
      count: orders.length,
      amountPaise: sumPaise(orders).toString(),
      byStatus: groupByStatus(orders),
    },
    forecast: {
      basis: 'IfOpenOrdersPaidInFull',
      count: openOrders.length,
      amountPaise: sumPaise(openOrders).toString(),
    },
  };
}

/** Slices a sorted selection using the requested `limit` and `after` seek key, just like the report API. */
function servePage(
  facts: readonly MoneyFact[],
  url: URL,
  scope: 'Provider' | 'Account',
  accountId: string | null,
): BillingMoneyReport {
  const limit = Number(url.searchParams.get('limit') ?? '50');
  const after = url.searchParams.get('after');
  const remaining = after ? facts.filter(row => compareFacts(parseSeekKey(after), row) < 0) : facts;
  const items = remaining.slice(0, limit);
  const nextCursor = remaining.length > limit ? seekKey(items[items.length - 1]) : null;
  return {
    ...sample,
    scope,
    accountId,
    summary: summarize(facts),
    items,
    nextCursor,
  };
}

/** Session and report answers derived from the same sorted selections and requested page size. */
async function serveFixtures(page: Page, fixture: Fixture, width: number) {
  page.on('console', message => {
    if (message.type() === 'error') {
      fixture.problems.push(message.text());
    }
  });
  page.on('pageerror', error => fixture.problems.push(error.message));
  await page.setViewportSize({ width, height: 900 });
  await page.route('**/api/admin/auth/session', route =>
    route.fulfill({
      json: {
        adminId: 'c3333333-3333-4333-8333-333333333333',
        sessionId: 'c4444444-4444-4444-8444-444444444444',
        capabilities: fixture.capabilities,
        accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      },
    }),
  );
  await page.route('**/api/admin/reports/money**', route => {
    const url = new URL(route.request().url());
    expect(route.request().method()).toBe('GET');
    const selectedAccount = url.searchParams.get('accountId');
    const body = selectedAccount
      ? servePage(confirmedAccountFacts, url, 'Account', selectedAccount)
      : servePage(providerFacts, url, 'Provider', null);
    fixture.pages.push({ url, items: body.items, nextCursor: body.nextCursor });
    return route.fulfill({ json: body });
  });
}

async function openReport(page: Page, origin: string, width: number) {
  if (width < 900) {
    await page.getByRole('button', { name: 'Open navigation' }).click();
    // The open drawer moves focus to its close control; links are reachable only once it is open.
    await expect(page.getByRole('button', { name: 'Close navigation' })).toBeFocused();
  }
  await page.getByRole('navigation', { name: 'Console sections' }).getByRole('link', { name: 'Billing' }).click();
  await expect(page).toHaveURL(origin + '/payments');
  if (width <= 640) {
    const section = page.getByRole('combobox', { name: 'Billing workspace sections' });
    await expect(section).toHaveValue('payments');
    await section.selectOption('report');
    await expect(section).toHaveValue('report');
  } else {
    await page.getByRole('tab', { name: 'Money Report' }).click();
    await expect(page.getByRole('tab', { name: 'Money Report' })).toHaveAttribute('aria-selected', 'true');
  }
  await expect(page).toHaveURL(origin + '/reports/money');
  await expect(page.getByRole('heading', { level: 1, name: 'Money report' })).toBeVisible();
}

/** Verified money, uncertain refunds, unpaid orders and the forecast are separate; page 1 returns all 25 rows. */
async function assertProviderSummary(page: Page, fixture: Fixture) {
  await expect(page.getByTestId('money-gross')).toContainText('₹2,420.00 · 24 recorded');
  await expect(page.getByTestId('money-net')).toContainText('₹2,420.00');
  await expect(page.getByTestId('money-uncertain')).toContainText('Outcome unknown: 1 recorded · ₹45.00');
  await expect(page.getByTestId('money-unpaid')).toContainText('Payment window closed: 1 recorded · ₹120.00');
  await expect(page.getByTestId('money-unpaid')).not.toContainText('Quote expired');
  await expect(page.getByTestId('money-settlement')).toContainText('Unavailable — no bank settlement evidence is recorded');
  await expect(page.getByTestId('money-forecast')).toContainText('If these open orders are paid in full: ₹120.00');
  await expect(page.getByTestId('money-forecast')).toContainText('never added to verified or net money');
  await expect(page.getByTestId('money-row')).toHaveCount(25);
  await expect(page.getByTestId('money-row').first()).toContainText('Refund · Outcome unknown · ₹45.00');
  await expect(page.getByTestId('money-row').first()).toContainText('approved amount, decided 31 Jan 2028, 04:30:00 UTC');
  await expect(page.getByTestId('money-row').nth(1)).toContainText('3 shops');
  await expect(page.getByTestId('money-row').nth(1)).toContainText('provider capture 31 Jan 2028, 04:30:00 UTC');
  await expect(page.getByTestId('money-row-fact').nth(1)).toHaveText(receipt.factId);
  const firstPage = fixture.pages[0];
  expect(firstPage.url.searchParams.get('limit')).toBe('25');
  expect(firstPage.items).toHaveLength(25);
  expect(firstPage.nextCursor).toBe(seekKey(firstPage.items[24]));
}

/** Orders live on page 2 after the 25th row: the kind filter says so until keyboard continuation loads them. */
async function continueAndFilterOrders(page: Page, fixture: Fixture) {
  await page.getByTestId('money-view-Order').click();
  await expect(page.getByTestId('money-partial')).toBeVisible();
  await expect(page.getByTestId('money-empty')).toHaveCount(0);
  await page.getByTestId('money-more').focus();
  await page.keyboard.press('Enter');
  await expect(page.getByTestId('money-row')).toHaveCount(3);
  const firstPage = fixture.pages[0];
  const secondPage = fixture.pages[1];
  expect(secondPage.url.searchParams.get('limit')).toBe('25');
  expect(secondPage.url.searchParams.get('after')).toBe(firstPage.nextCursor);
  expect(secondPage.nextCursor).toBeNull();
  const boundary = parseSeekKey(requiredValue(firstPage.nextCursor));
  for (const row of secondPage.items) {
    expect(compareFacts(boundary, row)).toBeLessThan(0);
  }
  await expect(page.getByTestId('money-row-forecast')).toHaveCount(1);
  await expect(page.getByTestId('money-row').nth(2)).toContainText('Payment window closed');
  await expect(page.getByTestId('money-row').nth(2)).toContainText('frozen full price, payable until 31 Jan 2028, 04:30:00 UTC');
  await page.getByTestId('money-view-All').click();
  await expect(page.getByTestId('money-row')).toHaveCount(28);
  await expect(page.getByTestId('money-more')).toHaveCount(0);
}

/** Filtering by dates, currency and account replaces every visible fact; here the refund has since been confirmed. */
async function filterToAccount(page: Page, fixture: Fixture, width: number) {
  await page.getByLabel('From (first day)').fill('2028-01-31');
  await page.getByLabel('To (last day)').fill('2028-02-01');
  await page.getByLabel('Currency').selectOption('INR');
  await selectFixture(page.getByLabel('Account (optional)'), account);
  await page.getByTestId('money-apply').click();
  await expect(page.getByTestId('money-gross')).toContainText('₹120.00 · 1 recorded');
  await expect(page.getByTestId('money-net')).toContainText('₹75.00');
  await expect(page.getByTestId('money-refunds')).toContainText('₹45.00 · 1 recorded');
  await expect(page.getByTestId('money-settlement')).toContainText('Unavailable');
  await expect(page.getByTestId('money-forecast')).toContainText('₹0.00 · 0 recorded');
  const filtered = requiredValue(fixture.pages.at(-1));
  expect(filtered.url.searchParams.get('from')).toBe('2028-01-31T00:00:00+05:30');
  expect(filtered.url.searchParams.get('to')).toBe('2028-02-02T00:00:00+05:30');
  expect(filtered.url.searchParams.get('accountId')).toBe(account);
  expect(filtered.url.searchParams.has('after')).toBe(false);
  expect(filtered.nextCursor).toBeNull();
  await expect(page.getByTestId('money-row')).toHaveCount(2);
  await expect(page.getByTestId('money-row').first()).toContainText('Refund · Confirmed · ₹45.00');
  await expect(page.getByTestId('money-row').first()).toContainText('Confirmed 31 Jan 2028, 04:33:00 UTC');
  await page.getByTestId('money-view-Order').click();
  await expect(page.getByTestId('money-empty')).toBeVisible();
  await page.getByTestId('money-view-All').click();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

/** The report, its navigation link, month words and amounts follow the chosen shipped locale. */
async function switchLanguage(page: Page, width: number) {
  await page.getByTestId('console-language').click();
  await page.locator('.adm-lang-option[data-lang="hi-IN"]').click();
  await expect(page.getByRole('heading', { level: 1, name: 'धन रिपोर्ट' })).toBeVisible();
  await expect(page.getByTestId('money-settlement')).toContainText('उपलब्ध नहीं');
  if (width <= 640) {
    await expect(page.locator('adm-workspace-tabs select option:checked')).toContainText('धन रिपोर्ट');
  } else {
    await expect(page.getByRole('tab', { name: 'धन रिपोर्ट' })).toBeVisible();
  }
  await expect(page.getByTestId('money-evaluated-at')).toContainText('31 जन॰ 2028, 04:33:00 UTC');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

/** A session without Billing never shows or asks for finance facts. */
async function assertDeniedWithoutBilling(page: Page, fixture: Fixture) {
  fixture.capabilities = ['support'];
  const before = fixture.pages.length;
  await page.reload();
  await expect(page.getByTestId('money-denied')).toContainText('Only Billing administrators');
  await expect(page.getByTestId('money-summary')).toHaveCount(0);
  expect(fixture.pages.length).toBe(before);
}

for (const width of [1440, 390]) {
  for (const { spec, mode } of PALETTE_MODE_MATRIX) {
    test(`money report palette ${spec.id} ${mode} at ${width}px`, async ({ page }) => {
      const server = await startStaticServer(resolve('dist/ADMIN/browser'));
      const fixture: Fixture = { capabilities: ['billing'], pages: [], problems: [] };
      try {
        await seedPalette(page, spec.id, mode);
        await serveFixtures(page, fixture, width);
        await serveChoices(page, [account], [], true);
        await page.goto(server.origin + '/reports/money');
        await expect(page.getByTestId('money-row')).toHaveCount(25);
        await assertConsolePalette(page, spec, mode);
        await expect(page.getByTestId('money-gross')).toContainText('₹2,420.00');
        await expect(page.getByTestId('money-uncertain')).toContainText('Outcome unknown');
        await expect(page.getByTestId('money-apply')).toHaveCSS('background-color', hexToCssRgb(spec[mode].primary));
        await expectContrastAtLeast(page.getByTestId('money-gross').locator('dd'), 4.5, 'gross amount');
        await expectContrastAtLeast(page.getByTestId('money-net').locator('dd'), 4.5, 'net amount');
        await expectContrastAtLeast(page.getByTestId('money-forecast'), 4.5, 'forecast warning');
        await expectContrastAtLeast(page.getByTestId('money-uncertain-total'), 4.5, 'uncertain refund');
        await expectContrastAtLeast(page.getByTestId('money-row').first().locator('td').first(), 4.5, 'refund row');
        await expectContrastAtLeast(page.getByTestId('money-apply'), 4.5, 'apply button');
        await expect(page.getByTestId('money-currency')).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
        await assertMoneyFocus(page);
        if (spec.id !== 'ib-default') await assertSelectChevron(page);
        await assertRefundSelection(page);
        expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
        expect(fixture.problems).toEqual([]);
      } finally {
        await server.close();
      }
    });
  }
}

for (const width of [1440, 390]) {
  test(`populated report keeps selection through palette switch at ${width}px`, async ({ page }) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    const fixture: Fixture = { capabilities: ['billing'], pages: [], problems: [] };
    try {
      await seedPalette(page, 'lagoon', 'dark');
      await serveFixtures(page, fixture, width);
      await serveChoices(page, [account], [], true);
      await page.goto(server.origin + '/reports/money');
      await expect(page.getByTestId('money-row')).toHaveCount(25);
      await assertSelectForcedColors(page);
      await assertRefundSelection(page);
      await switchReportPalette(page);
      await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
      await expect(page.getByTestId('money-gross')).toContainText('₹2,420.00');
      await expect(page.getByTestId('money-view-Refund')).toHaveAttribute('aria-pressed', 'true');
      await expect(page.getByTestId('money-row')).toHaveCount(1);
      await expect(page.getByTestId('money-row')).toHaveAttribute('data-kind', 'Refund');
      await expectContrastAtLeast(page.getByTestId('money-uncertain-total'), 4.5, 'switched refund status');
      await assertSelectForcedColors(page);
      await assertSelectChevron(page);
      await assertMoneyFocus(page);
      await assertRefundSelection(page);
      expect(fixture.problems).toEqual([]);
    } finally {
      await server.close();
    }
  });
}
