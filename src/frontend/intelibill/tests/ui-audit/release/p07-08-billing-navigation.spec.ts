import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, test, type Locator, type Page } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { SHOP_A, session, shops, startPurchaseReceivingServer } from './purchase-receiving-server';

// P07-08 merchant matrix: the real production bundle and the real nine dictionaries. Licensing responses are
// contract-shaped routed HTTP fixtures (subscription-status-v1, shop-trading-authority-v1, license-notices-v1);
// PostgreSQL authority and privacy are proven separately by the licensing integration tests (P0209, P0701).
const BUILD = resolve(__dirname, '../../../dist/INVENTORY/browser');
type Dictionary = Record<string, unknown>;
const dictionary = (lang: string) =>
  JSON.parse(readFileSync(resolve(__dirname, `../../../public/assets/i18n/${lang}.json`), 'utf8')) as Dictionary;
function tr(dict: Dictionary, key: string, values: Record<string, string> = {}): string {
  const raw = key.split('.').reduce<unknown>((node, part) => (node as Dictionary)[part], dict);
  if (typeof raw !== 'string') throw new Error(`Missing ${key}`);
  return Object.entries(values).reduce((out, [name, value]) => out.replaceAll(`{{${name}}}`, value), raw);
}

const paidThrough = '2028-02-29T18:30:00.123456Z';
const term = {
  termId: '44444444-4444-4444-8444-444444444444', state: 'Active', evidenceState: 'Complete', basis: 'Paid',
  billingPeriod: 'Month', timeZone: 'Asia/Kolkata', startsAt: '2028-01-31T18:30:00Z', paidThrough,
  graceEndsAt: '2028-03-07T18:30:00.5Z', accessEndsAt: '2028-03-07T18:30:00.5Z', nextDeadline: paidThrough,
  nextPeriodEndsAt: null, coverageMode: 'Independent', purchasedCapacity: 1, memberAllowance: 5,
  sourceReference: 'p07-08-fixture', developmentFixture: false, commercial: null,
};
const shopStatus = {
  schemaVersion: 1, shopId: SHOP_A, evaluatedAt: '2028-02-20T04:30:00Z', state: 'Active', term, accountId: null,
  observeOnly: true, entitlementSynchronization: 'NotAvailable', paymentVerification: 'NotAvailable',
};
const authority = {
  schemaVersion: 1, shopId: SHOP_A, authorityVerifiedAt: '2028-02-20T04:30:00Z', validUntil: '2028-02-22T04:30:00Z', enforced: false,
};

/** Independently computed day/month/year and clock in Kolkata for the locale, with the source fraction appended. */
function exactIst(lang: string, instant: string, fraction: string) {
  const part = (options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat(lang, { timeZone: 'Asia/Kolkata', ...options }).format(new Date(instant));
  const numerals = new Intl.NumberFormat(lang, { useGrouping: false });
  const digits = [...fraction].map(digit => numerals.format(Number(digit))).join('');
  const clock = part({ hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });
  return { day: part({ day: 'numeric' }), clock: `${clock}.${digits} IST` };
}

interface Ledger { readonly licensing: string[]; readonly commercial: string[]; readonly errors: string[] }

async function install(page: Page, lang: string, width: number, statusFailures = 0): Promise<Ledger> {
  const ledger: Ledger = { licensing: [], commercial: [], errors: [] };
  page.on('pageerror', error => ledger.errors.push(error.message));
  page.on('console', message => {
    if (message.type() === 'error' && message.text().includes('ERROR')) ledger.errors.push(message.text());
  });
  const staff = { ...session(SHOP_A), shops: shops.map(shop => ({ ...shop, role: 'Staff' })) };
  await page.setViewportSize({ width, height: 900 });
  await page.addInitScript(([value, language]) => {
    localStorage.setItem('inventory.auth.session.local', JSON.stringify(value));
    localStorage.setItem('inventory.preferences.language', language as string);
  }, [staff, lang] as const);
  let failures = statusFailures;
  await page.route('**/api/billing/**', route => {
    ledger.commercial.push(new URL(route.request().url()).pathname);
    return route.fulfill({ status: 403, json: { code: 'Billing.NotMember', status: 403 } });
  });
  await page.route('**/api/licensing/**', route => {
    const path = new URL(route.request().url()).pathname;
    ledger.licensing.push(path);
    if (/checkout|payment|confirmation|orders|razorpay/i.test(path)) ledger.commercial.push(path);
    if (path.endsWith(`/shops/${SHOP_A}/status`)) {
      if (failures-- > 0) return route.fulfill({ status: 503, json: { code: 'Licensing.Unavailable', status: 503 } });
      return route.fulfill({ json: shopStatus });
    }
    if (path.endsWith(`/shops/${SHOP_A}/trading-authority`)) return route.fulfill({ json: authority });
    if (path.endsWith(`/shops/${SHOP_A}/notices`)) {
      const notices = {
        schemaVersion: 1, shopId: SHOP_A, evaluatedAt: shopStatus.evaluatedAt, notices: [], nextDueAt: null, nextCursor: null,
      };
      return route.fulfill({ json: notices });
    }
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound', status: 404 } });
  });
  return ledger;
}

async function press(page: Page, target: Locator, key = 'Tab', limit = 80) {
  for (let step = 0; step < limit; step++) {
    if (await target.evaluate(node => node === document.activeElement || node.contains(document.activeElement)).catch(() => false)) return;
    await page.keyboard.press(key);
  }
  throw new Error('Target not reachable by keyboard');
}

async function openStatusByKeyboard(page: Page, dict: Dictionary, narrow: boolean) {
  const label = tr(dict, 'shell.shopStatus');
  if (narrow) {
    const trigger = page.getByRole('button', { name: tr(dict, 'shell.appName') }).first();
    await press(page, trigger);
    await page.keyboard.press('Enter');
    await expect(trigger).toHaveAttribute('aria-expanded', 'true');
    await expect(page.locator('.mobile-nav-drawer')).toBeVisible();
  }
  // PanelMenu exposes each top-level destination as a focusable header (role button) wrapping its link.
  const scope = narrow ? page.locator('.mobile-nav-drawer') : page.locator('app-sidebar-nav');
  const link = scope.getByRole('navigation', { name: tr(dict, 'shell.mainNavigation') }).getByRole('button', { name: label });
  await press(page, link);
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/billing\/status$/);
  if (narrow) {
    // The modal drawer closes after navigation and hands focus back to its trigger.
    await expect(page.locator('.mobile-nav-drawer')).toHaveCount(0);
    await expect(page.locator('.mobile-menu-trigger')).toBeFocused();
  }
}

async function noOverflow(page: Page, width: number) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

test.use({ serviceWorkers: 'block', timezoneId: 'America/New_York', locale: 'en-US' });

for (const width of [320, 1440]) {
  for (const lang of SUPPORTED_LANGUAGES) {
    test(`staff reaches shop access status by keyboard in ${lang} at ${width}px`, async ({ page }, info) => {
      const server = await startPurchaseReceivingServer(BUILD);
      const dict = dictionary(lang);
      try {
        const ledger = await install(page, lang, width, 1);
        // Start from an ordinary operational page in the shell (the POS), cold, with the selected language.
        await page.goto(`${server.origin}/sales/new`);
        await page.locator('.shell-main').waitFor();
        await expect(page.locator('html')).toHaveAttribute('lang', lang);
        await openStatusByKeyboard(page, dict, width <= 768);
        await expect(page.getByRole('heading', { level: 1, name: tr(dict, 'billing.status.heading') })).toBeVisible();
        await expect(page.getByTestId('verification-unavailable')).toHaveText(tr(dict, 'billing.status.unavailable'));

        const retry = page.getByTestId('status-retry');
        await press(page, retry);
        await page.keyboard.press('Enter');
        await expect(page.getByTestId('status-state')).toContainText(tr(dict, 'billing.status.states.Active'));
        const expected = exactIst(lang, paidThrough, '123456');
        const deadline = page.getByTestId('paid-through');
        await expect(deadline.locator('time')).toHaveAttribute('datetime', paidThrough);
        await expect(deadline).toContainText(expected.day);
        await expect(deadline).toContainText(expected.clock);
        await expect(page.getByTestId('status-zone')).toContainText(tr(dict, 'billing.status.zone'));
        await expect(page.getByTestId('trading-authority-deadline')).toBeVisible();
        const box = await deadline.boundingBox();
        expect(box && box.x >= 0 && box.x + box.width <= width).toBe(true);
        await noOverflow(page, width);

        // Ordinary staff: operational status only, no prices, payment actions or commercial requests.
        const text = await page.locator('main, app-subscription-status-page').first().innerText();
        expect(text).not.toMatch(/₹|INR/);
        await expect(page.getByTestId('commercial-price')).toHaveCount(0);
        await expect(page.getByTestId('confirmation-list')).toHaveCount(0);
        expect(ledger.commercial).toEqual([]);
        expect(ledger.errors).toEqual([]);
        if (lang === 'ta-IN' || lang === 'hi-IN') {
          await page.screenshot({ path: info.outputPath(`p07-08-status-${lang}-${width}.png`), fullPage: true });
        }
      } finally {
        await server.close();
      }
    });
  }
}
