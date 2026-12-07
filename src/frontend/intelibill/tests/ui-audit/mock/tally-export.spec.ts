import { expect, test, type Page, type Route } from '@playwright/test';

import type { TallyBatch, TallyBatchRequest, TallyProfile, TallyProfileUpdate } from '../../../src/app/features/tally/models/tally.models';
import { createShellScenario, installShellFixture, type ShellRole } from '../fixtures/shell.fixture';

const FILE_NAME = 'tally-books.xml';
const profile: TallyProfile = {
  companyName: 'Green Mart',
  invoiceMode: 'AccountsOnly',
  walkInHandling: 'CashLedger',
  salesLedgerMode: 'Single',
  defaultGodownName: 'Main Location',
  voucherTypeNames: { Sales: 'Sales' },
  version: 1,
  mappings: [],
};

test('downloads tracked books, re-downloads the original file, and changes item mode', async ({ page }, testInfo) => {
  if (testInfo.project.name === 'chromium-mobile') await page.setViewportSize({ width: 390, height: 844 });
  const mock = await installTallyFixture(page);
  await page.goto('/reports/tally');
  await expect(page.getByRole('heading', { name: 'Tally export', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Download tracked export' })).toBeEnabled();
  await expectFit(page);
  await page.screenshot({ path: testInfo.outputPath('tally-export.png') });

  await page.getByLabel('From date').fill('2026-11-01');
  await page.getByLabel('To date').fill('2026-11-30');
  const downloaded = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Download tracked export' }).click();
  expect((await downloaded).suggestedFilename()).toBe(FILE_NAME);
  expect(mock.batches).toEqual([{ from: '2026-11-01', to: '2026-11-30', scope: 'All', mode: 'OnlyNew' }]);
  await expect(page.getByRole('status').filter({ hasText: 'vouchers 1' })).toBeVisible();

  await page.getByRole('button', { name: 'History', exact: true }).click();
  const redownloadButton = page.getByRole('button', { name: 'Download ' + FILE_NAME });
  await expect(redownloadButton).toBeVisible();
  await expectFit(page);
  await page.screenshot({ path: testInfo.outputPath('tally-history.png') });
  const repeated = page.waitForEvent('download');
  await redownloadButton.click();
  expect((await repeated).suggestedFilename()).toBe(FILE_NAME);

  await page.getByRole('button', { name: 'Settings', exact: true }).click();
  await expect(page.getByLabel('Company name')).toHaveValue('Green Mart');
  await page.getByLabel('Invoice mode').selectOption({ label: 'Item invoices' });
  await page.getByRole('button', { name: 'Save profile', exact: true }).click();
  await expect(page.getByText('Tally profile saved.')).toBeVisible();
  expect(mock.updates.at(-1)?.invoiceMode).toBe('ItemInvoice');
  await expectFit(page);
  await page.screenshot({ path: testInfo.outputPath('tally-settings.png') });
  const tenders = page.getByText('Cash, banks and tenders', { exact: true });
  await tenders.click();
  await tenders.scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath('tally-settings-tenders.png') });

  await page.getByRole('button', { name: 'Export', exact: true }).click();
  await page.getByLabel('As of date').fill('2026-10-31');
  const opening = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Download opening balances' }).click();
  expect((await opening).suggestedFilename()).toBe('opening.xml');
});

test('permits manager reads and routes staff away from the Tally workspace', async ({ page }) => {
  await installTallyFixture(page, 'Manager');
  await page.goto('/reports/tally?tab=settings');
  await expect(page.getByLabel('Company name')).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Save profile' })).toHaveCount(0);

  await page.unrouteAll({ behavior: 'wait' });
  await installTallyFixture(page, 'Staff');
  await page.goto('/reports/tally');
  await expect(page).not.toHaveURL(/\/reports\/tally/);
  await expect(page.getByRole('heading', { name: 'Tally export', exact: true })).toHaveCount(0);
});

async function installTallyFixture(page: Page, role: ShellRole = 'Owner') {
  const batches: TallyBatchRequest[] = [];
  const updates: TallyProfileUpdate[] = [];
  let settings = profile;
  await installShellFixture(page, createShellScenario({ role }));
  await page.route('**/api/shops/*/tally-profile', route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: settings });
    const update = route.request().postDataJSON() as TallyProfileUpdate;
    updates.push(update);
    settings = { ...settings, ...update, version: settings.version + 1 };
    return route.fulfill({ json: settings });
  });
  await page.route('**/api/bank-accounts', route => route.fulfill({ json: [] }));
  await page.route('**/api/expenses/categories', route => route.fulfill({ json: [{ id: 'category', name: 'Office supplies' }] }));
  await page.route(url => url.pathname === '/api/exports/tally/batches', route => {
    if (route.request().method() === 'GET') {
      return route.fulfill({ json: { items: batches.map(historyItem), nextCursor: null } });
    }
    batches.push(route.request().postDataJSON() as TallyBatchRequest);
    return fulfillXml(route, FILE_NAME);
  });
  await page.route('**/api/exports/tally/batches/one/file', route => fulfillXml(route, FILE_NAME));
  await page.route('**/api/exports/tally/opening-balances?*', route => fulfillXml(route, 'opening.xml'));
  return { batches, updates };
}

function historyItem(range: TallyBatchRequest): TallyBatch {
  return {
    ...range,
    id: 'one',
    requestedAt: '2026-12-01T00:00:00Z',
    masterCount: 2,
    voucherCount: 1,
    alterCount: 0,
    cancelCount: 0,
    fileName: FILE_NAME,
    canDownload: true,
  };
}

function fulfillXml(route: Route, name: string): Promise<void> {
  return route.fulfill({
    contentType: 'application/xml',
    body: '<ENVELOPE/>',
    headers: {
      'Content-Disposition': `attachment; filename="${name}"`,
      'Access-Control-Expose-Headers': 'Content-Disposition, X-Tally-Batch-Id, X-Tally-Master-Count, X-Tally-Voucher-Count',
      'X-Tally-Batch-Id': 'one',
      'X-Tally-Master-Count': '2',
      'X-Tally-Voucher-Count': '1',
    },
  });
}

async function expectFit(page: Page): Promise<void> {
  const overflowing = await page.locator('.tally-workspace').evaluate(workspace => {
    const rightEdge = workspace.getBoundingClientRect().right;
    return [...workspace.querySelectorAll('.tally-panel, .tally-panel p, .tally-fields .ib-input, .ib-table-viewport')].some(element =>
      element.getBoundingClientRect().right > rightEdge + 1,
    );
  });
  expect(overflowing).toBe(false);
}
