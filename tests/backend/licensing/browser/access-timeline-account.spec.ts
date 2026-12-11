import { requiredValue } from './required-value';
import { chooseRecord } from './record-picker';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, test, type Browser, type Page, type Response } from '@playwright/test';
import { fillSecret, otp } from './admin-recovery-fixture';

interface Fixture {
  account: string;
  shop: string;
  restriction: string;
  transferAccount: string;
  destinationAccount: string;
  handoffAccount: string;
  exception: string;
  permitEnd: string;
  step: number;
  password: string;
  operators: Record<string, { Email: string; Seed: string }>;
}

const scratch = requiredValue(process.env['ACCESS_TIMELINE_TEMPORARY']);
const origin = requiredValue(process.env['ACCESS_TIMELINE_ADMIN_WEB']);
const evidence = requiredValue(process.env['ACCESS_TIMELINE_EVIDENCE_DIR']);
const fixture: Fixture = JSON.parse(readFileSync(join(scratch, 'fixture.json'), 'utf8'));
const timelinePath = '/accounts/' + fixture.account + '/timeline';
const observations: Record<string, unknown> = {};

async function signIn(page: Page, role: string) {
  const operator = fixture.operators[role];
  await page.goto(origin + '/auth/sign-in');
  await page.getByLabel('Email', { exact: true }).fill(operator.Email);
  await fillSecret(page, 'Password', fixture.password);
  await fillSecret(page, 'Authenticator code', otp(operator.Seed, fixture.step));
  const signed = page.waitForResponse(r => r.url().endsWith('/api/admin/auth/sign-in') && r.request().method() === 'POST');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  expect((await signed).status()).toBe(200);
  await expect(page).toHaveURL(origin + '/');
}

function overviewResponse(page: Page) {
  return page.waitForResponse(r => r.url().includes('/api/admin/accounts/' + fixture.account + '/access-overview'));
}

async function body(response: Response) {
  expect(response.status()).toBe(200);
  expect(response.headers()['cache-control']).toContain('no-store');
  return response.json();
}

interface ShopView {
  shopId: string;
  access?: { commercial?: { pricePaise: number } };
  devices?: { knownPermitEnd: string };
  propagation: {
    state: string;
    delivery: string;
    desiredShopRevision: number;
    acknowledgedShopRevision: number;
    merchantAppliedAt: string | null
  };
}

/** The console's INR display form, e.g. ₹1,499.00, computed independently of the app's formatter. */
function inr(paise: number): string {
  return '₹' + Math.trunc(paise / 100).toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',') + '.' + (paise % 100).toString().padStart(2, '0');
}

/** Commercial readers see the purchased price rendered on the shop and on its paid-term row. */
async function expectRenderedPrice(page: Page, shop: ShopView) {
  const card = page.locator('[data-shop-id="' + fixture.shop + '"]');
  await expect(card.getByTestId('access-price')).toHaveText(inr(requiredValue(requiredValue(shop.access).commercial).pricePaise));
  await expect(page.locator('[data-kind="PaidTermRecorded"]').first().getByTestId('timeline-price')).toBeVisible();
}

/** Asserted only after the shop card's visible sections rendered, so absence is meaningful. */
async function expectNoRenderedPrice(page: Page) {
  await expect(page.getByTestId('access-price')).toHaveCount(0);
  await expect(page.getByTestId('timeline-price')).toHaveCount(0);
  await expect(page.locator('main')).not.toContainText('₹');
}

function shopOf(overview: { items: ShopView[] }): ShopView {
  return requiredValue(overview.items.find(item => item.shopId === fixture.shop));
}

/** Support reaches the timeline from the account lookup with the keyboard and sees pending propagation. */
async function checkSupport(page: Page) {
  await signIn(page, 'support');
  await page.goto(origin + '/accounts');
  await chooseRecord(page.locator('#status-account'), fixture.account);
  await page.getByRole('button', { name: 'Read access status' }).click();
  const link = page.getByTestId('account-timeline-link');
  await link.focus();
  const read = overviewResponse(page);
  await page.keyboard.press('Enter');
  const overview = await body(await read);
  await expect(page).toHaveURL(origin + timelinePath);
  expect(overview.partitions).toEqual(['Access', 'Restrictions', 'Closures', 'Devices', 'Propagation']);
  expect(JSON.stringify(overview)).not.toContain('pricePaise');
  const shop = shopOf(overview);
  expect(shop.propagation.state).toBe('Pending');
  expect(shop.propagation.delivery).toBe('AwaitingAcknowledgement');
  expect(shop.propagation.desiredShopRevision).toBeGreaterThan(shop.propagation.acknowledgedShopRevision);
  expect(Date.parse(requiredValue(shop.devices).knownPermitEnd)).toBe(Date.parse(fixture.permitEnd));
  const card = page.locator('[data-shop-id="' + fixture.shop + '"]');
  await expect(card.getByTestId('shop-trading')).toContainText('Blocked');
  await expect(card.getByTestId('shop-trading')).toContainText('Restriction');
  await expect(card.getByTestId('access-basis')).toHaveText('Paid subscription');
  await expect(card.getByTestId('access-state')).toHaveText('Active');
  await expect(card.getByTestId('propagation-state')).toContainText('waiting for confirmation');
  await expect(card.getByTestId('devices-outstanding')).toHaveText('1');
  await expect(card.getByTestId('devices-known-end')).toContainText('UTC');
  await expect(page.locator('[data-kind="SuspensionRecorded"][data-source-id="' + fixture.restriction + '"]')).toHaveCount(1);
  await expect(page.locator('[data-kind="PaidTermRecorded"]').first()).toBeVisible();
  await expectNoRenderedPrice(page);
  await expect(card.getByTestId('access-next-change')).toContainText('Paid period ends');
  await expect(page.getByTestId('decision-receipt').first()).toContainText('waiting for confirmation');
  await page.getByTestId('account-timeline-locale').selectOption('hi-IN');
  await expect(card.getByTestId('propagation-state')).toContainText('पावती की प्रतीक्षा');
  await expect(card.getByTestId('access-next-change')).toContainText('सशुल्क अवधि समाप्त');
  await expect(page.locator('[data-kind="SuspensionRecorded"]')).toContainText('निलंबन दर्ज किया गया');
  await page.getByTestId('account-timeline-locale').selectOption('en-IN');
  await card.getByTestId('shop-timeline-link').focus();
  const scopeRead = overviewResponse(page);
  const historyRead = page.waitForResponse(r => r.url().includes('/api/admin/accounts/' + fixture.account + '/timeline?')
    && new URL(r.url()).searchParams.get('shop') === fixture.shop);
  await page.keyboard.press('Enter');
  for (const result of await Promise.all([scopeRead, historyRead])) {
    expect(new URL(result.url()).searchParams.get('shop')).toBe(fixture.shop);
    expect((await body(result)).shopId).toBe(fixture.shop);
  }
  await expect(page.getByTestId('workflow-restrictions')).toHaveAttribute('href',
    '/restrictions?account=' + fixture.account + '&shop=' + fixture.shop);
  observations['pending'] = shop.propagation;
  observations['devices'] = shop.devices;
  observations['access'] = shop.access;
  await page.getByTestId('workflow-restrictions').focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(new RegExp('/restrictions\\?account=' + fixture.account));
  await expect(page.locator('#restriction-account')).toHaveAttribute('value', fixture.account);
}

/** After signed delivery and the merchant's receipt, the same page shows the acknowledged heads. */
async function checkAcknowledged(page: Page) {
  writeFileSync(join(scratch, 'ack.req'), 'deliver');
  await expect.poll(() => existsSync(join(scratch, 'ack.ack')), { timeout: 60_000 }).toBe(true);
  const read = overviewResponse(page);
  await page.goto(origin + timelinePath);
  const shop = shopOf(await body(await read));
  expect(shop.propagation.state).toBe('Applied');
  expect(shop.propagation.acknowledgedShopRevision).toBe(shop.propagation.desiredShopRevision);
  expect(shop.propagation.merchantAppliedAt).not.toBeNull();
  const card = page.locator('[data-shop-id="' + fixture.shop + '"]');
  await expect(card.getByTestId('propagation-state')).toContainText('Applied');
  await expect(card.getByTestId('propagation-applied-at')).toContainText('UTC');
  await expect(card.getByTestId('devices-outstanding')).toHaveText('1');
  observations['acknowledged'] = shop.propagation;
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByTestId('account-timeline-locale').selectOption('hi-IN');
  await expect(page.locator('h1')).toHaveText('खाता पहुँच समयरेखा');
  await expect(card.getByTestId('access-next-change')).toContainText('सशुल्क अवधि समाप्त');
  await expect(card.getByTestId('access-basis')).toHaveText('भुगतान की गई सदस्यता');
  await expect(page.locator('[data-kind="SuspensionRecorded"]')).toContainText('निलंबन दर्ज किया गया');
  await expect(page.getByTestId('decision-receipt').first()).toContainText('पावती मिली');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  await page.screenshot({ path: join(evidence, 'timeline-support-hi-390.png'), fullPage: true });
}

async function checkManagerNavigation(page: Page) {
  await page.goto(origin + '/accounts/' + fixture.transferAccount + '/timeline');
  const outgoing = page.locator('[data-kind="CoverageTransferredOut"]');
  const transfer = outgoing.getByTestId('workflow-transfer');
  await transfer.focus();
  const id = await outgoing.getAttribute('data-source-id');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(origin + '/accounts/' + fixture.transferAccount + '/coverage-transfers?transfer=' + id);
  await expect(page.getByTestId('transfer-allocation')).toContainText(fixture.destinationAccount);
  await page.goto(origin + '/accounts/' + fixture.destinationAccount + '/timeline');
  const incoming = page.locator('[data-kind="CoverageTransferredIn"]');
  await expect(incoming).toBeVisible();
  await expect(incoming.getByRole('link')).toHaveCount(0);
  await page.goto(origin + '/accounts/' + fixture.handoffAccount + '/timeline');
  await page.locator('[data-kind="CoverageHandoff"]').getByTestId('workflow-exception').focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(origin + '/accounts/' + fixture.handoffAccount + '/coverage-exceptions?exception=' + fixture.exception);
  await expect(page.getByTestId('exception-preview')).toBeVisible();
  observations['managerNavigation'] = { transfer: id, exception: fixture.exception };
}

async function checkRole(browser: Browser, role: string) {
  const page = await browser.newPage();
  try {
    await signIn(page, role);
    const read = overviewResponse(page);
    await page.goto(origin + timelinePath);
    const overview = await body(await read);
    const shop = shopOf(overview);
    const card = page.locator('[data-shop-id="' + fixture.shop + '"]');
    await expect(card.getByTestId('shop-trading')).toContainText('Restriction');
    if (role === 'billing') {
      expect(shop.access?.commercial?.pricePaise).toBeGreaterThan(0);
      expect(shop.devices).toBeUndefined();
      await expect(card.getByTestId('shop-devices')).toHaveCount(0);
      await expect(page.locator('[data-kind="SuspensionRecorded"]')).toHaveCount(0);
      await expectRenderedPrice(page, shop);
      const payment = page.getByTestId('workflow-payment').first();
      await payment.focus();
      await page.keyboard.press('Enter');
      await expect(page).toHaveURL(new RegExp('/payments\\?account=' + fixture.account + '&order='));
    } else if (role === 'licensing-manager') {
      expect(shop.access?.commercial?.pricePaise).toBeGreaterThan(0);
      await expect(card.getByTestId('devices-outstanding')).toHaveText('1');
      await expectRenderedPrice(page, shop);
      await expect(page.getByTestId('workflow-reopening')).toHaveAttribute('href', '/restrictions/reopening?account=' + fixture.account);
    } else {
      expect(JSON.stringify(overview)).not.toContain('pricePaise');
      expect(shop.access).toBeUndefined();
      await expect(card.getByTestId('shop-access')).toHaveCount(0);
      await expect(card.getByTestId('devices-outstanding')).toHaveText('1');
      await expect(page.locator('[data-kind="PaidTermRecorded"]')).toHaveCount(0);
      await expect(page.locator('[data-kind="SuspensionRecorded"]')).toHaveCount(1);
      await expect(card.getByTestId('shop-trading-state')).toHaveText('Blocked');
      await expectNoRenderedPrice(page);
    }
    observations[role] = overview.partitions;
    await page.screenshot({ path: join(evidence, 'timeline-' + role + '.png'), fullPage: true });
    if (role === 'licensing-manager') await checkManagerNavigation(page);
  } finally {
    await page.close();
  }
}

test('OperatorTimelineExplainsAccessAndPropagation', async ({ page, browser }) => {
  await checkSupport(page);
  await checkAcknowledged(page);
  for (const role of ['billing', 'licensing-manager', 'security-administrator'])
    await checkRole(browser, role);
  writeFileSync(join(evidence, 'access-timeline-observations.json'), JSON.stringify(observations, null, 2));
});
