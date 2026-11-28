import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, test } from '@playwright/test';
import { startStaticServer } from './static-server';

// The provider session and every HTTP answer below are fixtures shaped by the pinned v1 contract sample; the Angular
// assets are the real production build. This proves what the built report shows for those facts, not live provider
// money, and nothing here is bank settlement evidence.
const contract = JSON.parse(readFileSync(resolve('../../../tests/contracts/licensing/billing-money-report-v1.json'), 'utf-8'));
const sample = contract.sample;
const receipt = sample.items[3];
const refund = sample.items[2];
const orders = sample.items.slice(0, 2);
const account = receipt.accountId as string;
const confirmed = {
  ...sample,
  accountId: account,
  scope: 'Account',
  summary: { ...sample.summary, confirmedRefunds: { amountPaise: '4500', count: 1 }, netConfirmed: { amountPaise: '7500' },
    uncertainRefunds: [] },
  items: [{ ...refund, status: 'Confirmed', eventAt: '2028-01-31T04:33:00+00:00' }, receipt],
  nextCursor: null,
};

for (const width of [1440, 390]) {
  test(`billing operator reconciles verified money at ${width}px`, async ({ page }, info) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    const problems: string[] = [];
    const reads: URL[] = [];
    let capabilities = ['billing'];
    page.on('console', message => { if (message.type() === 'error') problems.push(message.text()); });
    page.on('pageerror', error => problems.push(error.message));
    try {
      await page.setViewportSize({ width, height: 900 });
      await page.route('**/api/admin/auth/session', route => route.fulfill({ json: {
        adminId: 'c3333333-3333-4333-8333-333333333333', sessionId: 'c4444444-4444-4444-8444-444444444444',
        capabilities, accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      } }));
      await page.route('**/api/admin/reports/money**', route => {
        const url = new URL(route.request().url());
        reads.push(url);
        expect(route.request().method()).toBe('GET');
        if (url.searchParams.get('accountId')) return route.fulfill({ json: confirmed });
        const after = url.searchParams.get('after');
        return route.fulfill({ json: after === 'page-2'
          ? { ...sample, items: orders, nextCursor: null }
          : { ...sample, items: [refund, receipt], nextCursor: 'page-2' } });
      });

      await page.goto(server.origin + '/');
      if (width < 900) await page.getByRole('button', { name: 'Open navigation' }).click();
      await page.getByRole('link', { name: 'Money Report' }).click();
      await expect(page).toHaveURL(server.origin + '/reports/money');
      await expect(page.getByRole('heading', { level: 1, name: 'Money report' })).toBeVisible();

      // Verified money, uncertain refunds, unpaid orders and the forecast are separate; settlement is explicitly unknown.
      await expect(page.getByTestId('money-gross')).toContainText('₹120.00 · 1 recorded');
      await expect(page.getByTestId('money-net')).toContainText('₹120.00');
      await expect(page.getByTestId('money-uncertain')).toContainText('Outcome unknown: 1 recorded · ₹45.00');
      await expect(page.getByTestId('money-settlement')).toContainText('Unavailable — no bank settlement evidence is recorded');
      await expect(page.getByTestId('money-forecast')).toContainText('If these open orders are paid in full: ₹120.00');
      await expect(page.getByTestId('money-forecast')).toContainText('never added to verified or net money');
      await expect(page.getByTestId('money-row')).toHaveCount(2);
      await expect(page.getByTestId('money-row').first()).toContainText('Refund · Outcome unknown · ₹45.00');
      await expect(page.getByTestId('money-row').nth(1)).toContainText('3 shops');
      await page.screenshot({ path: info.outputPath('money-report-unknown-refund.png'), fullPage: true });

      // The next page continues the same frozen selection with the server's cursor.
      await page.getByTestId('money-more').focus();
      await page.keyboard.press('Enter');
      await expect(page.getByTestId('money-row')).toHaveCount(4);
      expect(reads.at(-1)!.searchParams.get('after')).toBe('page-2');
      await page.getByTestId('money-view-Order').click();
      await expect(page.getByTestId('money-row')).toHaveCount(2);
      await expect(page.getByTestId('money-row-forecast')).toHaveCount(1);

      // Filtering by dates, currency and account replaces every visible fact; here the refund has since been confirmed.
      await page.getByLabel('From (first day)').fill('2028-01-31');
      await page.getByLabel('To (last day)').fill('2028-02-01');
      await page.getByLabel('Currency').selectOption('INR');
      await page.getByLabel('Account (optional)').fill(account);
      await page.getByLabel('Account (optional)').press('Enter');
      await expect(page.getByTestId('money-net')).toContainText('₹75.00');
      await expect(page.getByTestId('money-refunds')).toContainText('₹45.00 · 1 recorded');
      await expect(page.getByTestId('money-settlement')).toContainText('Unavailable');
      const filtered = reads.at(-1)!;
      expect(filtered.searchParams.get('from')).toBe('2028-01-31T00:00:00+05:30');
      expect(filtered.searchParams.get('to')).toBe('2028-02-02T00:00:00+05:30');
      expect(filtered.searchParams.get('accountId')).toBe(account);
      expect(filtered.searchParams.has('after')).toBe(false);
      await expect(page.getByTestId('money-empty')).toBeVisible();
      await page.getByTestId('money-view-All').click();
      await expect(page.getByTestId('money-row')).toHaveCount(2);
      await expect(page.getByTestId('money-row').first()).toContainText('Refund · Confirmed · ₹45.00');
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      await page.screenshot({ path: info.outputPath('money-report-confirmed-refund.png'), fullPage: true });

      await page.getByLabel('Language').selectOption('hi-IN');
      await expect(page.getByRole('heading', { level: 1, name: 'धन रिपोर्ट' })).toBeVisible();
      await expect(page.getByTestId('money-settlement')).toContainText('उपलब्ध नहीं');
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      await page.screenshot({ path: info.outputPath('money-report-hindi.png'), fullPage: true });
      await page.getByLabel('भाषा').selectOption('en-IN');

      // A session without Billing never shows or asks for finance facts.
      capabilities = ['support'];
      const before = reads.length;
      await page.reload();
      await expect(page.getByTestId('money-denied')).toContainText('Only Billing administrators');
      await expect(page.getByTestId('money-summary')).toHaveCount(0);
      expect(reads.length).toBe(before);
      expect(problems).toEqual([]);
    } finally {
      await server.close();
    }
  });
}
