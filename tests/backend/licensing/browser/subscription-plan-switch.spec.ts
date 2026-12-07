import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';

function required(name: string): string {
  const value = process.env['PLAN_SWITCH_' + name];
  if (!value) throw new Error('Missing plan-switch fixture variable ' + name);
  return value;
}

const evidence = required('EVIDENCE');
const origin = required('WEB');
const checkout = origin + '/billing/accounts/' + required('ACCOUNT') + '/checkout';

async function signIn(page: Page) {
  await page.goto(origin + '/login');
  await page.locator('#identifier').fill(required('OWNER'));
  await page.locator('#password').fill(required('PASSWORD'));
  await page.locator('button[type=submit]').click();
  await expect(page).not.toHaveURL(/\/login/);
}

async function openPlanQuote(page: Page, period: 'month' | 'year') {
  await page.goto(origin + '/billing?tab=plans');
  await page.getByRole('button', { name: 'Calendar ' + period }).click();
  const created = page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/orders'));
  await page.locator('a[href*="plan=' + required('TARGET') + '"]').click();
  const response = await created;
  expect(response.status()).toBe(201);
  await expect(page.getByTestId('checkout-unused-credit')).toHaveText('-₹200.00');
}

test('@purchase owner reviews the monthly and annual credit and pays the annual balance', async ({ page }) => {
  await signIn(page);
  await openPlanQuote(page, 'month');
  await expect(page.getByTestId('checkout-full-price')).toHaveText('₹3,000.00');
  await expect(page.getByTestId('checkout-total')).toHaveText('₹2,800.00');
  await page.screenshot({ path: join(evidence, 'credited-monthly-quote.png'), fullPage: true });
  await openPlanQuote(page, 'year');
  await expect(page.getByTestId('checkout-full-price')).toHaveText('₹30,000.00');
  await expect(page.getByTestId('checkout-total')).toHaveText('₹29,800.00');
  await page.screenshot({ path: join(evidence, 'credited-annual-quote.png'), fullPage: true });
  await page.getByRole('checkbox').check();
  await page.getByRole('button', { name: 'Accept quote' }).click();
  await page.getByTestId('payment-start').click();
  await page.getByTestId('payment-simulator-capture').click();
  await expect(page.getByTestId('payment-confirmed')).toBeVisible();
});

test('@applied verified payment starts a full year and applies to the shop', async ({ page }) => {
  await signIn(page);
  await page.goto(checkout + '?order=' + required('ORDER'));
  await expect(page.getByTestId('payment-applied')).toHaveText('Access applied to all 1 shops');
  await expect(page.getByTestId('payment-term')).toContainText('11 Apr 2027');
  await expect(page.getByTestId('payment-term')).toContainText('11 Apr 2028');
  await page.screenshot({ path: join(evidence, 'paid-and-applied.png'), fullPage: true });
});
