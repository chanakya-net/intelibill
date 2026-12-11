import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, test, type Locator, type Page } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { RAZORPAY_SCRIPT_URL } from '../../../src/app/features/billing/checkout/razorpay-checkout';
import { SHOP_A, session, shops, startPurchaseReceivingServer } from './purchase-receiving-server';

// BillingNavigation merchant matrix: the real production bundle and the real nine dictionaries. Licensing and billing read
// responses are contract-shaped routed HTTP fixtures; PostgreSQL authority, receipt cursor scope and privacy are
// proven separately by the licensing integration tests (AccessStatus, PaymentConfirmation, LicenceNoticePlanning).
const BUILD = resolve(__dirname, '../../../dist/INVENTORY/browser');
const ACCOUNT = '51000000-0000-4000-8000-000000000001';
const ORDER = '52000000-0000-4000-8000-000000000002';
const ATTEMPT = '53000000-0000-4000-8000-000000000003';
const CONF_ONLINE = '55555555-5555-4555-8555-555555555551';
const CONF_MANUAL = '55555555-5555-4555-8555-555555555552';
const SHOP_HASH = createHash('sha256').update(SHOP_A).digest('hex');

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
  sourceReference: 'billing-navigation-fixture', developmentFixture: false, commercial: null,
};
const shopStatus = {
  schemaVersion: 1, shopId: SHOP_A, evaluatedAt: '2028-02-20T04:30:00Z', state: 'Active', term, accountId: null,
  observeOnly: true, entitlementSynchronization: 'NotAvailable', paymentVerification: 'NotAvailable',
};
const authority = {
  schemaVersion: 1, shopId: SHOP_A, authorityVerifiedAt: '2028-02-20T04:30:00Z', validUntil: '2028-02-22T04:30:00Z', enforced: false,
};
const acceptedQuote = {
  schemaVersion: 1, accountId: ACCOUNT, orderId: ORDER, reference: 'ORD-8M7P-K9V2', revision: 1,
  planVersionId: '54000000-0000-4000-8000-000000000004',
  planName: 'Starter Monthly', planVersion: 1, period: 'Month', termId: null, amountPaise: 12000, currency: 'INR',
  priceBasis: 'TaxInclusiveFinal', capacity: 1, membersPerShop: 5, shopCount: 1, shopHash: SHOP_HASH,
  snapshotHash: 'a'.repeat(64), customerTermsVersion: 'terms-v1', refundPolicyVersion: 'refund-v1',
  billingTimeZone: 'Asia/Kolkata', previewStartsAt: '2028-02-20T04:30:00Z', previewEndsAt: '2028-03-20T04:30:00Z',
  expiresAt: '2028-02-21T04:30:00Z', startRule: 'Fulfilment', graceDaysIncluded: 0, developmentFixture: false,
  acceptance: { operationKey: '55000000-0000-4000-8000-000000000005', snapshotHash: 'a'.repeat(64), acceptedAt: '2028-02-20T04:30:00Z' },
};
const verifiedPendingAccess = {
  schemaVersion: 1, accountId: ACCOUNT, orderId: ORDER, attemptId: ATTEMPT, payment: 'Verified', fulfilment: 'Fulfilled',
  access: 'Applying', amountPaise: 12000, currency: 'INR', startedAt: '2028-02-20T04:31:00Z', verifiedAt: '2028-02-20T04:32:00Z',
  termId: term.termId, termStartsAt: '2028-02-20T04:32:00Z', termEndsAt: '2028-03-20T04:32:00Z',
  shopsTotal: 1, shopsApplied: 0, canStart: false, launch: null,
};
const ONLINE_REFERENCE = 'RCT-8M7P-K9V2';
const MANUAL_REFERENCE = 'RCT-7K3M-P9X2';
const receiptRows = [
  { confirmationId: CONF_ONLINE, accountId: ACCOUNT, orderId: ORDER, source: 'Online', amountPaise: 12000, currency: 'INR',
    reference: ONLINE_REFERENCE, paymentReference: 'PAY-8M7P-K9V2', refundableAmountPaise: 12000,
    verifiedAt: '2028-02-20T04:32:00Z', issuedAt: '2028-02-20T04:32:01Z', issuanceBasis: 'Verification' },
  { confirmationId: CONF_MANUAL, accountId: ACCOUNT, orderId: ORDER, source: 'Manual', amountPaise: 12000, currency: 'INR',
    reference: MANUAL_REFERENCE, paymentReference: 'MAN-7K3M-P9X2', refundableAmountPaise: 4500,
    verifiedAt: '2028-02-20T04:33:00Z', issuedAt: '2028-02-20T04:33:01Z', issuanceBasis: 'Verification' },
];
const allowedStaffLicensing = new Set([
  `/api/licensing/shops/${SHOP_A}/status`,
  `/api/licensing/shops/${SHOP_A}/trading-authority`,
  `/api/licensing/shops/${SHOP_A}/notices`,
]);

/** Independently computed day/month/year and clock in Kolkata for the locale, with the source fraction appended. */
function exactIst(lang: string, instant: string, fraction: string) {
  const numberingSystem = lang === 'bn-IN' ? 'beng' : undefined;
  const part = (options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat(lang, { timeZone: 'Asia/Kolkata', numberingSystem, ...options }).format(new Date(instant));
  const numerals = new Intl.NumberFormat(lang, { numberingSystem, useGrouping: false });
  const digits = [...fraction].map(digit => numerals.format(Number(digit))).join('');
  const clock = part({ hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });
  return { day: part({ day: 'numeric' }), clock: `${clock}.${digits} IST` };
}

interface Ledger {
  readonly licensing: string[];
  readonly commercial: string[];
  readonly provider: string[];
  readonly mutations: string[];
  readonly errors: string[];
}

function isProviderRequest(url: string, appOrigin: string): boolean {
  if (url === RAZORPAY_SCRIPT_URL) return true;
  try {
    const parsed = new URL(url);
    return parsed.origin !== appOrigin && /razorpay|checkout|payment/i.test(parsed.href);
  } catch {
    return /razorpay/i.test(url);
  }
}

async function attachProviderGuards(page: Page, origin: string, ledger: Ledger) {
  page.on('pageerror', error => ledger.errors.push(error.message));
  page.on('console', message => {
    if (message.type() === 'error' && message.text().includes('ERROR')) ledger.errors.push(message.text());
  });
  page.on('request', request => {
    if (isProviderRequest(request.url(), origin) && !ledger.provider.includes(request.url())) {
      ledger.provider.push(request.url());
    }
  });
  await page.route('https://checkout.razorpay.com/**', route => {
    if (!ledger.provider.includes(route.request().url())) ledger.provider.push(route.request().url());
    return route.abort();
  });
  await page.route(url => isProviderRequest(url.href, origin), route => {
    if (!ledger.provider.includes(route.request().url())) ledger.provider.push(route.request().url());
    return route.abort();
  });
}

async function installStaff(page: Page, origin: string, lang: string, width: number, statusFailures = 0): Promise<Ledger> {
  const ledger: Ledger = { licensing: [], commercial: [], provider: [], mutations: [], errors: [] };
  await attachProviderGuards(page, origin, ledger);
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
      return route.fulfill({ json: {
        schemaVersion: 1,
        shopId: SHOP_A,
        evaluatedAt: shopStatus.evaluatedAt,
        notices: [],
        nextDueAt: null,
        nextCursor: null
      } });
    }
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound', status: 404 } });
  });
  return ledger;
}

async function installBillingReceipt(page: Page, origin: string, lang: string, width: number): Promise<Ledger> {
  const ledger: Ledger = { licensing: [], commercial: [], provider: [], mutations: [], errors: [] };
  await attachProviderGuards(page, origin, ledger);
  const owner = session(SHOP_A);
  await page.setViewportSize({ width, height: 900 });
  await page.addInitScript(([value, language]) => {
    localStorage.setItem('inventory.auth.session.local', JSON.stringify(value));
    localStorage.setItem('inventory.preferences.language', language as string);
  }, [owner, lang] as const);
  let listAttempts = 0;
  let docAttempts = 0;
  await page.route('**/api/billing/**', route => {
    const req = route.request();
    const path = new URL(req.url()).pathname;
    if (req.method() !== 'GET') {
      ledger.mutations.push(`${req.method()} ${path}`);
      return route.fulfill({ status: 403, json: { code: 'Fixture.UnexpectedMutation' } });
    }
    if (path.endsWith(`/accounts/${ACCOUNT}/orders/${ORDER}`)) return route.fulfill({ json: acceptedQuote });
    if (path.endsWith(`/accounts/${ACCOUNT}/orders/${ORDER}/shops`)) {
      return route.fulfill({ json: {
        accountId: ACCOUNT,
        orderId: ORDER,
        items: [{ shopId: SHOP_A, name: 'Shop A', termId: null }],
        nextCursor: null
      } });
    }
    if (path.endsWith(`/accounts/${ACCOUNT}/orders/${ORDER}/payment`)) return route.fulfill({ json: verifiedPendingAccess });
    if (path.endsWith(`/accounts/${ACCOUNT}/orders/${ORDER}/payment/confirmations`)) {
      if (listAttempts++ === 0) return route.fulfill({ status: 503, json: { code: 'Billing.Unavailable', status: 503 } });
      return route.fulfill({ json: receiptRows });
    }
    if (path.endsWith(`/confirmations/${CONF_ONLINE}/document`)) {
      if (docAttempts++ === 0) return route.fulfill({ status: 503, json: { code: 'Billing.Unavailable', status: 503 } });
      return route.fulfill({ status: 200, contentType: 'text/plain; charset=utf-8', body: `PAYMENT CONFIRMATION ${CONF_ONLINE}\n` });
    }
    if (path.endsWith(`/orders/${ORDER}/documents`)) return route.fulfill({ json: [] });
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound', status: 404 } });
  });
  return ledger;
}

async function press(page: Page, target: Locator, key = 'Tab', limit = 100) {
  for (let step = 0; step < limit; step++) {
    if (await target.evaluate(node => node === document.activeElement || node.contains(document.activeElement)).catch(() => false)) return;
    await page.keyboard.press(key);
  }
  throw new Error('Target not reachable by keyboard');
}

async function openSubscriptionByKeyboard(page: Page, dict: Dictionary, narrow: boolean) {
  const label = tr(dict, 'shell.subscription');
  if (narrow) {
    const trigger = page.locator('.mobile-menu-trigger').first();
    await press(page, trigger);
    await page.keyboard.press('Enter');
    await expect(trigger).toHaveAttribute('aria-expanded', 'true');
    await expect(page.locator('.mobile-nav-drawer')).toBeVisible();
  }

  const nav = page.locator(narrow ? '.mobile-nav-drawer app-sidebar-nav' : '.shell-sidebar app-sidebar-nav');
  const shopSettingsToggle = nav.locator('[data-nav-group="shop-settings"]');
  if ((await shopSettingsToggle.getAttribute('aria-expanded')) !== 'true') {
    await press(page, shopSettingsToggle);
    await page.keyboard.press('Enter');
  }
  await press(page, nav.getByRole('link', { name: label }));
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/billing(?:\?.*)?$/);
  if (narrow) {
    await expect(page.locator('.mobile-nav-drawer')).toHaveCount(0);
  }
}

async function noOverflow(page: Page, width: number) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

test.use({ serviceWorkers: 'block', timezoneId: 'America/New_York', locale: 'en-US' });

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('BillingNavigation merchant billing navigation matrix', () => {
  let server: Awaited<ReturnType<typeof startPurchaseReceivingServer>>;

  test.beforeAll(async () => {
    server = await startPurchaseReceivingServer(BUILD);
  });

  test.afterAll(async () => {
    await server.close();
  });

  for (const width of [320, 1440]) {
    for (const lang of SUPPORTED_LANGUAGES) {
      test(`staff reaches shop access status by keyboard in ${lang} at ${width}px`, async ({ page }, info) => {
        const dict = dictionary(lang);
        expect(isProviderRequest(RAZORPAY_SCRIPT_URL, server.origin)).toBe(true);
        const ledger = await installStaff(page, server.origin, lang, width, 2);
        await page.goto(`${server.origin}/sales/new`);
        await page.locator('.shell-main').waitFor();
        await expect(page.locator('html')).toHaveAttribute('lang', lang);
        await openSubscriptionByKeyboard(page, dict, width <= 768);
        await expect(page.getByRole('heading', { level: 1, name: tr(dict, 'billing.hub.title') })).toBeVisible();
        await expect(page.getByTestId('verification-unavailable')).toHaveText(tr(dict, 'billing.status.unavailable'));

        const retry = page.getByTestId('status-retry').first();
        await press(page, retry);
        await page.keyboard.press('Enter');
        await expect(page.getByTestId('status-state')).toContainText(tr(dict, 'billing.status.states.Active'));
        await expect(page.getByTestId('what-happens-next')).toBeVisible();

        const techToggle = page.getByTestId('technical-details-toggle');
        await press(page, techToggle);
        await page.keyboard.press('Enter');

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

        // Ordinary staff: operational status only, no prices, payment actions, commercial reads or provider scripts.
        const text = await page.locator('main, app-subscription-hub-page').first().innerText();
        expect(text).not.toMatch(/₹|INR/);
        await expect(page.getByTestId('subscription-step-tabs')).toHaveCount(0);
        await expect(page.getByTestId('commercial-price')).toHaveCount(0);
        await expect(page.getByTestId('confirmation-list')).toHaveCount(0);
        await expect(page.locator('script[src*="razorpay"]')).toHaveCount(0);
        expect(ledger.provider).toEqual([]);
        expect(ledger.commercial).toEqual([]);
        expect(ledger.licensing.length).toBeGreaterThanOrEqual(3);
        expect(ledger.licensing.filter(path => !allowedStaffLicensing.has(path))).toEqual([]);
        expect(ledger.errors).toEqual([]);
        if (lang === 'ta-IN' || lang === 'hi-IN') {
          await page.screenshot({ path: info.outputPath(`billing-navigation-status-${lang}-${width}.png`), fullPage: true });
        }
      });

      test(`billing member traverses verified receipt retry and confirmation by keyboard in ${lang} at ${width}px`,
        async ({ page }, info) => {
        const dict = dictionary(lang);
        const ledger = await installBillingReceipt(page, server.origin, lang, width);
        await page.goto(`${server.origin}/billing/accounts/${ACCOUNT}/checkout?order=${ORDER}`);
        await page.locator('.shell-main').waitFor();
        await expect(page.locator('html')).toHaveAttribute('lang', lang);

        // Verified payment receipt and pending access application are distinct live status regions.
        await expect(page.getByTestId('payment-confirmed')).toHaveText(tr(dict, 'billing.checkout.payment.confirmed'));
        await expect(page.getByTestId('payment-access-status')).toHaveAttribute('role', 'status');
        await expect(page.getByTestId('payment-access-status'))
          .toContainText(tr(dict, 'billing.checkout.payment.applying', { applied: '0', total: '1' }));

        const listButton = page.getByRole('button', { name: tr(dict, 'billing.checkout.payment.confirmation.view') });
        await press(page, listButton);
        await page.keyboard.press('Enter');
        const receiptSection = page.locator('app-payment-confirmation-links');
        await expect(receiptSection.getByRole('alert'))
          .toHaveText(tr(dict, 'billing.checkout.payment.confirmation.listError'));
        await expect(listButton).toBeFocused();

        await page.keyboard.press('Enter');
        await expect(page.getByTestId('confirmation-status'))
          .toHaveText(tr(dict, 'billing.checkout.payment.confirmation.shown', { count: '2' }));
        await expect(receiptSection).toContainText(tr(dict, 'billing.checkout.payment.confirmation.sources.Online'));
        await expect(receiptSection).toContainText(tr(dict, 'billing.checkout.payment.confirmation.sources.Manual'));
        const refCode = receiptSection.getByTestId('confirmation-reference').first();
        await expect(refCode).toHaveText(ONLINE_REFERENCE);
        const refBox = await refCode.boundingBox();
        expect(refBox && refBox.x >= 0 && refBox.x + refBox.width <= width).toBe(true);

        const firstDownload = page.getByRole('button', {
          name: tr(dict, 'billing.checkout.payment.confirmation.downloadReference', { reference: ONLINE_REFERENCE }),
        });
        const secondDownload = page.getByRole('button', {
          name: tr(dict, 'billing.checkout.payment.confirmation.downloadReference', { reference: MANUAL_REFERENCE }),
        });
        await expect(secondDownload).toBeVisible();
        await press(page, firstDownload);
        await page.keyboard.press('Enter');
        await expect(receiptSection.getByRole('alert'))
          .toHaveText(tr(dict, 'billing.checkout.payment.confirmation.error'));
        await expect(page.getByTestId('confirmation-status')).toHaveText('');
        await expect(firstDownload).toBeFocused();

        await page.keyboard.press('Enter');
        await expect(page.getByTestId('confirmation-status'))
          .toHaveText(tr(dict, 'billing.checkout.payment.confirmation.downloadStarted', { reference: ONLINE_REFERENCE }));
        await expect(receiptSection.getByRole('alert')).toHaveCount(0);
        await expect(firstDownload).toBeFocused();
        await noOverflow(page, width);
        expect(ledger.mutations).toEqual([]);
        expect(ledger.provider).toEqual([]);
        expect(ledger.errors).toEqual([]);
        if (lang === 'hi-IN' || lang === 'ta-IN') {
          await page.screenshot({ path: info.outputPath(`billing-navigation-receipt-${lang}-${width}.png`), fullPage: true });
        }
      });
    }
  }
});
