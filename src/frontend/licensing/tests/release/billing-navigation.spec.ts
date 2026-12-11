import { requiredValue } from '../helpers/required-value';
import { serveChoices } from './record-picker-fixture';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { type Locator, type Page, expect, test } from '@playwright/test';
import type { AccessAttentionResponse } from '../../src/app/features/attention/access-attention-api.service';
import type { FinanceAttentionResponse } from '../../src/app/features/attention/finance-attention-api.service';
import { verifyBlockedCoveragePagesAt320px } from './billing-navigation-coverage-blocked';
import { startStaticServer } from './static-server';

// BillingNavigation provider console matrix: the real production bundle and the real nine dictionaries, with contract-shaped
// routed HTTP fixtures (finance-attention-v1, access-attention-v1, billing-documents, account-status, recovery).
// No PostgreSQL or live provider is involved here; backend integration tests cover persistence, authority and denial.
const locales = ['en-IN', 'hi-IN', 'kn-IN', 'ml-IN', 'mr-IN', 'te-IN', 'bn-IN', 'ta-IN', 'gu-IN'] as const;
type Locale = (typeof locales)[number];
type Dictionary = Record<string, Record<string, unknown>>;

const contract = (name: string) => JSON.parse(readFileSync(resolve(`../../../tests/contracts/licensing/${name}`), 'utf-8'));
const finance = (contract('finance-attention-v1.json') as { sample: FinanceAttentionResponse }).sample;
const access = (contract('access-attention-v1.json') as { sample: AccessAttentionResponse }).sample;
const dictionary = (locale: Locale) => JSON.parse(readFileSync(resolve(`src/assets/i18n/${locale}.json`), 'utf-8')) as Dictionary;

const paidDeadline = '2028-02-29T18:30:59.123456Z';
const graceDeadline = '2028-03-07T18:30:59.654321Z';

function text(dict: Dictionary, path: string, values: Record<string, string | number> = {}): string {
  const raw = path.split('.').reduce<unknown>((node, key) => (node as Record<string, unknown>)[key], dict);
  if (typeof raw !== 'string') throw new Error(`Missing ${path}`);
  return Object.entries(values).reduce((out, [key, value]) => out.replaceAll(`{{${key}}}`, String(value)), raw);
}

/** Independently computed expected wall-clock time (and optional fraction) in a zone, in the locale's own digits. */
function exactClock(page: Page, locale: Locale, instant: string, timeZone: string, zone: string, fraction = '') {
  return page.evaluate(
    ({ loc, iso, tz, label, frac }) => {
      // Evaluate in the browser's ICU to avoid Node/Chromium CLDR drift; bn-IN keeps Bengali numerals like formatZonedInstant.
      const numberingSystem = loc === 'bn-IN' ? 'beng' : undefined;
      const part = (options: Intl.DateTimeFormatOptions) =>
        new Intl.DateTimeFormat(loc, { timeZone: tz, numberingSystem, ...options }).format(new Date(iso));
      const numerals = new Intl.NumberFormat(loc, { numberingSystem, useGrouping: false });
      const digits = frac ? `.${[...frac].map(digit => numerals.format(Number(digit))).join('')}` : '';
      const clock = part({ hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });
      return { day: part({ day: 'numeric' }), text: `${clock}${digits} ${label}` };
    },
    { loc: locale, iso: instant, tz: timeZone, label: zone, frac: fraction },
  );
}

// A browser zone and locale outside India: the console must still show exact UTC and IST from the selected language.
test.use({ timezoneId: 'America/New_York', locale: 'en-US' });

/** Independently computed expected day unit for the contract target `1.00:00:00`, using the browser's ICU. */
const oneDay = (page: Page, locale: Locale) =>
  page.evaluate(
    (loc) => new Intl.NumberFormat(loc, { style: 'unit', unit: 'day', unitDisplay: 'long' }).format(1),
    locale,
  );

interface Ledger {
  readonly requests: string[];
  readonly mutations: string[];
  readonly problems: string[];
}

// eslint-disable-next-line max-lines-per-function -- Keep route registration order and per-test closure state intact.
async function serve(page: Page, width: number): Promise<Ledger> {
  const ledger: Ledger = { requests: [], mutations: [], problems: [] };
  page.on('console', message => {
    if (message.type() === 'error' && !message.text().includes('503 (Service Unavailable)')) ledger.problems.push(message.text());
  });
  page.on('pageerror', error => ledger.problems.push(error.message));
  await page.setViewportSize({ width, height: 900 });
  let docReads = 0;
  let endingRevalidations = 0;
  let statusReads = 0;
  let recoveryRevalidations = 0;
  const missingInvoice = requiredValue(finance.items.find(item => item.itemKind === 'MissingInvoice'));
  const recoveryItem = requiredValue(access.items.find(item => item.itemKind === 'ReviewedRecovery'));
  const orderSummary = {
    planName: 'Starter Monthly', period: 'Month', amountPaise: 12000, currency: 'INR',
    revision: 1, snapshotHash: 'b'.repeat(64), acceptedAt: missingInvoice.sourceAt,
  };
  // eslint-disable-next-line complexity, max-lines-per-function -- Preserve request matching order and shared mock state.
  await page.route('**/api/admin/**', route => {
    const request = route.request();
    const url = new URL(request.url());
    ledger.requests.push(url.pathname);
    if (request.method() === 'POST' && url.pathname.endsWith('/billing-documents/preview')) {
      const metadata = request.postDataJSON();
      return route.fulfill({ json: {
        schemaVersion: 1, accountId: missingInvoice.accountId, orderId: missingInvoice.orderId,
        order: orderSummary, paymentConfirmations: 1, documents: [],
        metadata, version: 1, previewDigest: 'c'.repeat(64),
      } });
    }
    if (request.method() !== 'GET') {
      ledger.mutations.push(`${request.method()} ${url.pathname}`);
      return route.fulfill({ status: 403, json: { code: 'Fixture.UnexpectedMutation' } });
    }
    if (url.pathname === '/api/admin/auth/session') {
      return route.fulfill({ json: {
        adminId: 'c3333333-3333-4333-8333-333333333333', sessionId: 'c4444444-4444-4444-8444-444444444444',
        capabilities: ['billing', 'support', 'licensing-manager', 'admin.recovery.review'],
        accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      } });
    }
    if (url.pathname === '/api/admin/auth/sign-in/context') return route.fulfill({ json: { requestToken: 'fixture-csrf' } });
    if (url.pathname === '/api/admin/attention/finance') return route.fulfill({ json: finance });
    if (url.pathname === '/api/admin/attention/access') {
      const kind = url.searchParams.get('kind');
      const itemId = url.searchParams.get('itemId');
      if (itemId && kind === 'EndingException') {
        // Keep the outage active through the automatic retry to exercise the keyboard recovery action.
        if (endingRevalidations++ < 2) return route.fulfill({ status: 503, json: { code: 'Service.Unavailable' } });
        return route.fulfill({ json: { ...access, items: [], nextCursor: null } });
      }
      if (itemId && kind === 'ReviewedRecovery') {
        if (recoveryRevalidations++ === 0) return route.fulfill({ status: 503, json: { code: 'Service.Unavailable' } });
        return route.fulfill({ json: {
          ...access,
          items: [{ ...recoveryItem, recovery: { ...requiredValue(recoveryItem.recovery), expiresAt: paidDeadline } }],
          nextCursor: null,
        } });
      }
      return route.fulfill({ json: access });
    }
    if (url.pathname.endsWith('/billing-documents')) {
      if (docReads++ === 0) return route.fulfill({ status: 503, json: { code: 'Service.Unavailable' } });
      return route.fulfill({ json: {
        schemaVersion: 1, accountId: missingInvoice.accountId, orderId: missingInvoice.orderId,
        order: orderSummary, paymentConfirmations: 1, documents: [],
      } });
    }
    if (url.pathname.endsWith('/closures')) return route.fulfill({ json: [] });
    if (url.pathname.endsWith('/status')) {
      if (statusReads++ === 0) return route.fulfill({ status: 503, json: { code: 'Service.Unavailable' } });
      return route.fulfill({ json: {
        evaluatedAt: access.evaluatedAt, nextCursor: null,
        items: [{
          status: {
            termId: '44444444-4444-4444-8444-444444444444', state: 'Grace', evidenceState: 'Complete', basis: 'Paid',
            billingPeriod: 'Month', timeZone: 'Asia/Kolkata', startsAt: '2028-01-31T18:30:00Z',
            paidThrough: paidDeadline, graceEndsAt: graceDeadline, accessEndsAt: graceDeadline, nextDeadline: graceDeadline,
            nextPeriodEndsAt: null, coverageMode: 'Independent', purchasedCapacity: 1, memberAllowance: 5,
            sourceReference: 'billing-navigation-admin-fixture', developmentFixture: false, commercial: null,
          },
          coveredShops: [{ shopId: '11111111-1111-4111-8111-111111111111', shopName: 'Fixture Shop' }],
          coveredShopCount: 1,
        }],
      } });
    }
    if (url.pathname.endsWith('/notifications')) {
      return route.fulfill({ json: {
        schemaVersion: 1, accountId: access.items[1].accountId, evaluatedAt: access.evaluatedAt,
        commercialIncluded: false, items: [], nextCursor: null,
      } });
    }
    if (url.pathname.endsWith('/device-permits')) {
      return route.fulfill({ json: {
        accountId: access.items[1].accountId, evaluatedAt: access.evaluatedAt,
        disconnectedQueues: 'Unknown', observedSince: access.evaluatedAt, devices: [],
      } });
    }
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });
  return ledger;
}

async function tabTo(page: Page, target: Locator, backwards = false, limit = 120): Promise<boolean[]> {
  const insideDrawer: boolean[] = [];
  for (let step = 0; step < limit; step++) {
    if (await target.evaluate(node => node === document.activeElement || node.contains(document.activeElement)).catch(() => false)) {
      return insideDrawer;
    }
    await page.keyboard.press(backwards ? 'Shift+Tab' : 'Tab');
    insideDrawer.push(await page.evaluate(() => !!document.activeElement?.closest('aside.adm-sidebar')));
  }
  throw new Error('Target not reachable by keyboard');
}

async function noOverflow(page: Page, width: number) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

async function openQueue(page: Page, dict: Dictionary, narrow: boolean, queue: 'finance' | 'access') {
  const nav = page.getByRole('navigation', { name: text(dict, 'console.shell.sections') });
  const fromContent = await page.evaluate(() => !!document.activeElement && document.activeElement !== document.body);
  if (narrow) {
    const toggle = page.getByRole('button', { name: text(dict, 'console.shell.openNavigation') });
    // A closed drawer is inert: its off-screen links are never in the Tab sequence before the toggle.
    expect(await tabTo(page, toggle, fromContent)).not.toContain(true);
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: text(dict, 'console.shell.closeNavigation') })).toBeFocused();
  }
  const link = nav.getByRole('link', { name: text(dict, 'console.workspaces.queue') });
  await tabTo(page, link, !narrow && fromContent);
  await expect(link).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/attention\/finance$/);
  if (queue === 'access') {
    const accessTab = page.getByRole('tab', { name: text(dict, 'attentionHub.accessTab') });
    await tabTo(page, accessTab);
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/attention\/access$/);
  }
}

async function checkFinanceAndInvoiceHandoff(page: Page, dict: Dictionary, locale: Locale, width: number) {
  const heading = page.getByRole('heading', { level: 1, name: text(dict, 'financeAttention.title') });
  await expect(heading).toBeFocused();
  const expectedDay = await oneDay(page, locale);
  await expect(page.getByTestId('attention-policy-configured'))
    .toContainText(text(dict, 'financeAttention.policyConfigured', { duration: expectedDay }));
  await expect(page.getByTestId('attention-policy-configured')).not.toContainText('1.00:00:00');
  await expect(page.getByTestId('attention-result-count'))
    .toHaveText(text(dict, 'financeAttention.resultCount', { shown: 4, total: 4 }));
  await expect(page.getByTestId('attention-evaluated-at').locator('time')).toHaveAttribute('datetime', finance.evaluatedAt);
  const financeEvaluatedUtc = await exactClock(page, locale, finance.evaluatedAt, 'UTC', 'UTC');
  await expect(page.getByTestId('attention-evaluated-at')).toContainText(financeEvaluatedUtc.text);
  await noOverflow(page, width);

  // Follow MissingInvoice via Tab + Enter and verify localized failure, keyboard retry and loaded destination.
  const action = page.locator('[data-kind="MissingInvoice"] [data-testid="attention-action"]');
  await expect(action).toHaveAttribute('href', /\/payments\/documents\?account=.+&order=.+/);
  await tabTo(page, action);
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/payments\/documents\?account=.+&order=.+/);
  await expect(page.getByRole('heading', { level: 1, name: text(dict, 'resolution.documents.title') })).toBeFocused();
  await expect(page.getByRole('alert')).toHaveText(text(dict, 'resolution.documents.errors.unavailable'));
  const loadOrder = page.getByRole('button', { name: text(dict, 'resolution.common.loadOrder') });
  await tabTo(page, loadOrder);
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { level: 2, name: text(dict, 'resolution.documents.orderHeading') })).toBeVisible();
  await expect(page.locator('main')).toContainText('Starter Monthly');

  // Verify localized required invoice fields, client-side validation error, and read-only preview attestation control.
  const pdfInput = page.getByLabel(text(dict, 'resolution.documents.fields.invoicePdf'));
  const issuerInput = page.getByLabel(text(dict, 'resolution.documents.fields.issuerName'));
  const referenceInput = page.getByLabel(text(dict, 'resolution.documents.fields.issuerReference'));
  const issuedOnInput = page.getByLabel(text(dict, 'resolution.documents.fields.issuedOn'));
  await expect(pdfInput).toBeVisible();
  await issuerInput.fill('Fixture Accounting');
  await referenceInput.fill('INV-BillingNavigation');
  await issuedOnInput.fill('2028-02-29');
  await pdfInput.setInputFiles({ name: 'bad..name?.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.7\n') });
  const previewBtn = page.getByRole('button', { name: text(dict, 'resolution.documents.previewAction') });
  await tabTo(page, previewBtn);
  await page.keyboard.press('Enter');
  await expect(page.getByRole('alert')).toHaveText(text(dict, 'resolution.documents.errors.invalidFileName'));

  await pdfInput.setInputFiles({ name: 'fixture-invoice.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.7\n') });
  await tabTo(page, previewBtn);
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { level: 2, name: text(dict, 'resolution.documents.previewHeading') })).toBeVisible();
  const attest = page.getByRole('checkbox', { name: text(dict, 'resolution.documents.confirmAttach') });
  const attachBtn = page.getByRole('button', { name: text(dict, 'resolution.documents.attachAction') });
  await expect(attest).toBeVisible();
  await expect(attachBtn).toBeDisabled();
  await tabTo(page, attest);
  await page.keyboard.press('Space');
  await expect(attest).toBeChecked();
  await expect(attachBtn).toBeEnabled();
  await noOverflow(page, width);
}

async function checkAccessAndDestinations(page: Page, dict: Dictionary, locale: Locale, narrow: boolean, width: number) {
  await expect(page.getByRole('heading', { level: 1, name: text(dict, 'accessAttention.title') })).toBeFocused();
  await expect(page.getByTestId('access-attention-result-count'))
    .toHaveText(text(dict, 'accessAttention.resultCount', { shown: access.items.length, total: access.counts.total }));
  const accessEvaluatedIst = await exactClock(page, locale, access.evaluatedAt, 'Asia/Kolkata', 'IST');
  const accessEvaluatedUtc = await exactClock(page, locale, access.evaluatedAt, 'UTC', 'UTC');
  await expect(page.getByTestId('access-evaluated-at')).toContainText(accessEvaluatedIst.text);
  await expect(page.getByTestId('access-evaluated-at')).toContainText(accessEvaluatedUtc.text);
  await noOverflow(page, width);

  // Follow EndingException -> /accounts, exercise both retries by keyboard with focus handoff, and verify exact deadlines + zoneNote.
  const grantAction = page.locator('[data-kind="EndingException"] [data-testid="access-attention-action"]').first();
  await tabTo(page, grantAction);
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/accounts\?account=.+&focus=grant/);
  await expect(page.getByRole('heading', { level: 1, name: text(dict, 'resolution.account.workbenchTitle') })).toBeFocused();
  const linkedRetry = page.getByTestId('linked-attention-retry');
  await expect(linkedRetry).toBeVisible();
  await tabTo(page, linkedRetry);
  await page.keyboard.press('Enter');
  const linkedResolved = page.getByTestId('linked-attention-resolved');
  await expect(linkedResolved).toHaveText(text(dict, 'resolution.account.linkedResolved'));
  await expect(linkedResolved).toBeFocused();

  const statusRetry = page.getByTestId('account-status-retry');
  await expect(statusRetry).toBeVisible();
  await tabTo(page, statusRetry);
  await page.keyboard.press('Enter');
  await expect(page.locator('[data-testid="focused-grant-panel"] h2').first()).toBeFocused();
  if (narrow) {
    await page.getByRole('combobox', { name: text(dict, 'resolution.account.tabs.ariaLabel') }).selectOption('overview');
  } else {
    await page.getByRole('tab', { name: text(dict, 'resolution.account.tabs.overview') }).click();
  }
  await expect(page.locator('[data-testid="provider-term"] h2').first()).toBeVisible();

  const paidExpected = await exactClock(page, locale, paidDeadline, 'Asia/Kolkata', 'IST', '123456');
  const graceExpected = await exactClock(page, locale, graceDeadline, 'Asia/Kolkata', 'IST', '654321');
  const paidCell = page.getByTestId('provider-paid-through');
  const graceCell = page.getByTestId('provider-grace-ends');
  await expect(paidCell.locator('time')).toHaveAttribute('datetime', paidDeadline);
  await expect(paidCell).toContainText(paidExpected.day);
  await expect(paidCell).toContainText(paidExpected.text);
  await expect(graceCell.locator('time')).toHaveAttribute('datetime', graceDeadline);
  await expect(graceCell).toContainText(graceExpected.day);
  await expect(graceCell).toContainText(graceExpected.text);
  await expect(page.getByTestId('provider-next-deadline').locator('time')).toHaveAttribute('datetime', graceDeadline);
  await expect(page.getByTestId('provider-zone-note')).toContainText(text(dict, 'resolution.account.zoneNote'));
  await expect(page.getByTestId('provider-zone-note')).toContainText('Asia/Kolkata (IST, UTC+05:30)');
  await noOverflow(page, width);

  // Return to access queue via keyboard navigation and follow ReviewedRecovery -> /security/recovery.
  await openQueue(page, dict, narrow, 'access');
  const recoveryAction = page.locator('[data-kind="ReviewedRecovery"] [data-testid="access-attention-action"]').first();
  await tabTo(page, recoveryAction);
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/security\/recovery\?recovery=.+/);
  await expect(page.getByRole('heading', { level: 1, name: text(dict, 'resolution.recovery.title') })).toBeFocused();
  await expect(page.getByTestId('linked-recovery-unavailable')).toContainText(text(dict, 'resolution.recovery.unavailable'));
  const retryRecovery = page.getByTestId('linked-recovery-retry');
  await tabTo(page, retryRecovery);
  await page.keyboard.press('Enter');
  const recoveryExpires = page.getByTestId('linked-recovery-expires');
  await expect(recoveryExpires.locator('time').first()).toHaveAttribute('datetime', paidDeadline);
  await expect(page.locator('#linked-recovery-heading')).toBeFocused();
  expect(
    await page.evaluate(() => !!document.querySelector('[data-testid="linked-recovery-card"]')?.closest('[role="status"],[aria-live]'))
  ).toBe(
    true
  );
  await expect(recoveryExpires).toContainText(paidExpected.day);
  await expect(recoveryExpires).toContainText(paidExpected.text);
  const paidUtcExpected = await exactClock(page, locale, paidDeadline, 'UTC', 'UTC', '123456');
  await expect(recoveryExpires).toContainText(paidUtcExpected.text);
  await noOverflow(page, width);
}

test.describe('BillingNavigation provider console navigation matrix', () => {
  let server: Awaited<ReturnType<typeof startStaticServer>>;

  test.beforeAll(async () => {
    server = await startStaticServer(resolve('dist/ADMIN/browser'));
  });

  test.afterAll(async () => {
    await server.close();
  });

  for (const width of [320, 1440]) {
    for (const locale of locales) {
      test(`provider console navigation and resolution handoffs in ${locale} at ${width}px`, async ({ page }, info) => {
        const dict = dictionary(locale);
        const narrow = width <= 960;
        const ledger = await serve(page, width);
        await serveChoices(page, finance.items.map(row => row.accountId));
        await page.goto(server.origin + '/');
        await page.getByTestId('console-language').click();
        await page.locator(`.adm-lang-option[data-lang="${locale}"]`).click();
        await expect(page.locator('html')).toHaveAttribute('lang', locale);
        await expect(page.getByRole('heading', { level: 1 })).toHaveText(text(dict, 'console.shell.eyebrow'));
        if (narrow) await expect(page.locator('aside.adm-sidebar')).toHaveCount(0);
        await noOverflow(page, width);

        await openQueue(page, dict, narrow, 'finance');
        await checkFinanceAndInvoiceHandoff(page, dict, locale, width);
        if (locale === 'hi-IN' || locale === 'ta-IN') {
          await page.screenshot({ path: info.outputPath(`billing-navigation-documents-${locale}-${width}.png`), fullPage: true });
        }

        await openQueue(page, dict, narrow, 'access');
        await checkAccessAndDestinations(page, dict, locale, narrow, width);
        if (locale === 'hi-IN' || locale === 'ta-IN') {
          await page.screenshot({ path: info.outputPath(`billing-navigation-recovery-${locale}-${width}.png`), fullPage: true });
        }

        if (narrow) {
          const toggle = page.getByRole('button', { name: text(dict, 'console.shell.openNavigation') });
          await toggle.focus();
          await page.keyboard.press('Enter');
          await expect(page.getByRole('button', { name: text(dict, 'console.shell.closeNavigation') })).toBeFocused();
          await page.keyboard.press('Shift+Tab');
          await expect(page.locator('aside.adm-sidebar')).toContainText(text(dict, 'console.workspaces.billing'));
          expect(await page.evaluate(() => !!document.activeElement?.closest('aside.adm-sidebar'))).toBe(true);
          await page.keyboard.press('Escape');
          await expect(toggle).toBeFocused();
          await expect(toggle).toHaveAttribute('aria-expanded', 'false');
        }
        expect(ledger.mutations).toEqual([]);
        expect(ledger.problems).toEqual([]);
      });
    }
  }

  for (const locale of locales) {
    test(`blocked coverage exception and transfer review localization in ${locale} at 320px`, async ({ page }, info) => {
      const dict = dictionary(locale);
      await verifyBlockedCoveragePagesAt320px(
        page,
        dict,
        locale,
        server.origin,
        locale === 'hi-IN' ? (name) => info.outputPath(name) : undefined,
      );
    });
  }
});
