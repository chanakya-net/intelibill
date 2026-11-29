import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { type Page, expect, test } from '@playwright/test';
import type { AccessAttentionResponse } from '../../src/app/features/attention/access-attention-api.service';
import type { FinanceAttentionResponse } from '../../src/app/features/attention/finance-attention-api.service';
import { startStaticServer } from './static-server';

// P07-08 provider console matrix: the real production bundle and the real nine dictionaries, with contract-shaped
// routed HTTP fixtures (finance-attention-v1, access-attention-v1). No PostgreSQL or live provider is involved here;
// backend integration tests cover persistence, authority and capability denial.
const locales = ['en-IN', 'hi-IN', 'kn-IN', 'ml-IN', 'mr-IN', 'te-IN', 'bn-IN', 'ta-IN', 'gu-IN'] as const;
type Locale = (typeof locales)[number];
type Dictionary = Record<string, Record<string, unknown>>;

const contract = (name: string) => JSON.parse(readFileSync(resolve(`../../../tests/contracts/licensing/${name}`), 'utf-8'));
const finance = (contract('finance-attention-v1.json') as { sample: FinanceAttentionResponse }).sample;
const access = (contract('access-attention-v1.json') as { sample: AccessAttentionResponse }).sample;
const dictionary = (locale: Locale) => JSON.parse(readFileSync(resolve(`src/assets/i18n/${locale}.json`), 'utf-8')) as Dictionary;

function text(dict: Dictionary, path: string, values: Record<string, string | number> = {}): string {
  const raw = path.split('.').reduce<unknown>((node, key) => (node as Record<string, unknown>)[key], dict);
  if (typeof raw !== 'string') throw new Error(`Missing ${path}`);
  return Object.entries(values).reduce((out, [key, value]) => out.replaceAll(`{{${key}}}`, String(value)), raw);
}

/** Independently computed expected wall-clock time in a zone, in the locale's own digits. */
const clock = (locale: Locale, instant: string, timeZone: string) => new Intl.DateTimeFormat(locale, {
  timeZone, hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
}).format(new Date(instant));

// A browser zone and locale outside India: the console must still show exact UTC and IST from the selected language.
test.use({ timezoneId: 'America/New_York', locale: 'en-US' });

/** Independently computed expected day unit for the contract target `1.00:00:00`. */
const oneDay = (locale: Locale) => new Intl.NumberFormat(locale, { style: 'unit', unit: 'day', unitDisplay: 'long' }).format(1);

interface Ledger {
  readonly requests: string[];
  readonly mutations: string[];
  readonly problems: string[];
}

async function serve(page: Page, width: number): Promise<Ledger> {
  const ledger: Ledger = { requests: [], mutations: [], problems: [] };
  page.on('console', message => { if (message.type() === 'error') ledger.problems.push(message.text()); });
  page.on('pageerror', error => ledger.problems.push(error.message));
  await page.setViewportSize({ width, height: 900 });
  await page.route('**/api/admin/**', route => {
    const request = route.request();
    const url = new URL(request.url());
    ledger.requests.push(url.pathname);
    if (request.method() !== 'GET') {
      ledger.mutations.push(`${request.method()} ${url.pathname}`);
      return route.fulfill({ status: 403, json: { code: 'Fixture.UnexpectedMutation' } });
    }
    if (url.pathname === '/api/admin/auth/session') {
      return route.fulfill({ json: {
        adminId: 'c3333333-3333-4333-8333-333333333333', sessionId: 'c4444444-4444-4444-8444-444444444444',
        capabilities: ['billing', 'support'], accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      } });
    }
    if (url.pathname === '/api/admin/attention/finance') return route.fulfill({ json: finance });
    if (url.pathname === '/api/admin/attention/access') return route.fulfill({ json: access });
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });
  return ledger;
}

/**
 * Presses Tab (from document entry) or Shift+Tab (from focused page content, which follows the navigation in DOM
 * order) until `target` is focused; fails if it is not reachable within `limit` key presses.
 */
async function tabTo(page: Page, target: ReturnType<Page['locator']>, limit = 80): Promise<boolean[]> {
  const backwards = await page.evaluate(() => !!document.activeElement && document.activeElement !== document.body);
  const insideDrawer: boolean[] = [];
  for (let step = 0; step < limit; step++) {
    if (await target.evaluate(node => node === document.activeElement).catch(() => false)) return insideDrawer;
    await page.keyboard.press(backwards ? 'Shift+Tab' : 'Tab');
    insideDrawer.push(await page.evaluate(() => !!document.activeElement?.closest('aside.adm-sidebar')));
  }
  throw new Error('Target not reachable by keyboard');
}

async function noOverflow(page: Page, width: number) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
}

async function openQueue(page: Page, dict: Dictionary, narrow: boolean, route: string, labelKey: string) {
  const nav = page.getByRole('navigation', { name: text(dict, 'console.shell.sections') });
  if (narrow) {
    const toggle = page.getByRole('button', { name: text(dict, 'console.shell.openNavigation') });
    // A closed drawer is inert: its off-screen links are never in the Tab sequence before the toggle.
    expect(await tabTo(page, toggle)).not.toContain(true);
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: text(dict, 'console.shell.closeNavigation') })).toBeFocused();
  }
  const link = nav.getByRole('link', { name: text(dict, labelKey) });
  if (narrow) {
    for (let step = 0; step < 40 && !(await link.evaluate(node => node === document.activeElement)); step++) {
      await page.keyboard.press('Tab');
    }
  } else {
    await tabTo(page, link);
  }
  await expect(link).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(new RegExp(`${route}$`));
}

async function checkFinance(page: Page, dict: Dictionary, locale: Locale, width: number) {
  const heading = page.getByRole('heading', { level: 1, name: text(dict, 'financeAttention.title') });
  await expect(heading).toBeFocused();
  await expect(page.getByTestId('attention-policy-configured'))
    .toContainText(text(dict, 'financeAttention.policyConfigured', { duration: oneDay(locale) }));
  await expect(page.getByTestId('attention-policy-configured')).not.toContainText('1.00:00:00');
  await expect(page.getByTestId('attention-result-count'))
    .toHaveText(text(dict, 'financeAttention.resultCount', { shown: 4, total: 4 }));
  await expect(page.getByTestId('attention-evaluated-at').locator('time')).toHaveAttribute('datetime', finance.evaluatedAt);
  await expect(page.getByTestId('attention-evaluated-at')).toContainText(`${clock(locale, finance.evaluatedAt, 'UTC')} UTC`);
  const action = page.locator('[data-kind="MissingInvoice"] [data-testid="attention-action"]');
  await expect(action).toHaveAttribute('href', /\/payments\/documents\?account=.+&order=.+/);
  await noOverflow(page, width);
}

async function checkAccess(page: Page, dict: Dictionary, locale: Locale, width: number) {
  await expect(page.getByRole('heading', { level: 1, name: text(dict, 'accessAttention.title') })).toBeFocused();
  await expect(page.getByTestId('access-attention-result-count'))
    .toHaveText(text(dict, 'accessAttention.resultCount', { shown: access.items.length, total: access.counts.total }));
  await expect(page.getByTestId('access-evaluated-at')).toContainText(`${clock(locale, access.evaluatedAt, 'Asia/Kolkata')} IST`);
  await expect(page.getByTestId('access-evaluated-at')).toContainText(`${clock(locale, access.evaluatedAt, 'UTC')} UTC`);
  await noOverflow(page, width);
}

for (const width of [320, 1440]) {
  for (const locale of locales) {
    test(`provider console navigation in ${locale} at ${width}px`, async ({ page }, info) => {
      const server = await startStaticServer(resolve('dist/ADMIN/browser'));
      const dict = dictionary(locale);
      const narrow = width <= 960;
      try {
        const ledger = await serve(page, width);
        await page.goto(server.origin + '/');
        await page.getByTestId('console-language').selectOption(locale);
        await expect(page.locator('html')).toHaveAttribute('lang', locale);
        await expect(page.getByRole('heading', { level: 1 })).toHaveText(text(dict, 'console.shell.eyebrow'));
        if (narrow) {
          await expect(page.locator('aside.adm-sidebar')).toHaveAttribute('inert', '');
        }
        await noOverflow(page, width);

        await openQueue(page, dict, narrow, '/attention/finance', 'financeAttention.navLabel');
        await checkFinance(page, dict, locale, width);
        if (locale === 'hi-IN' || locale === 'ta-IN') {
          await page.screenshot({ path: info.outputPath(`p07-08-finance-${locale}-${width}.png`), fullPage: true });
        }

        await openQueue(page, dict, narrow, '/attention/access', 'accessAttention.navLabel');
        await checkAccess(page, dict, locale, width);

        if (narrow) {
          const toggle = page.getByRole('button', { name: text(dict, 'console.shell.openNavigation') });
          await toggle.focus();
          await page.keyboard.press('Enter');
          await expect(page.getByRole('button', { name: text(dict, 'console.shell.closeNavigation') })).toBeFocused();
          // Shift+Tab from the first control wraps to the drawer's last link instead of leaving the modal drawer.
          await page.keyboard.press('Shift+Tab');
          await expect(page.locator('aside.adm-sidebar')).toContainText(text(dict, 'console.groups.commercial'));
          expect(await page.evaluate(() => !!document.activeElement?.closest('aside.adm-sidebar'))).toBe(true);
          await page.keyboard.press('Escape');
          await expect(toggle).toBeFocused();
          await expect(toggle).toHaveAttribute('aria-expanded', 'false');
        }
        expect(ledger.mutations).toEqual([]);
        expect(ledger.problems).toEqual([]);
        expect(ledger.requests.filter(path => !path.startsWith('/api/admin/auth/session'))
          .every(path => path === '/api/admin/attention/finance' || path === '/api/admin/attention/access')).toBe(true);
      } finally {
        await server.close();
      }
    });
  }
}
