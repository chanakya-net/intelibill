import { expect, test, type Page } from '@playwright/test';

import { mockExternalRequests } from '../support/audit-page';

const period = '2026-10';
const quarter = '2026-Q4';
const gstin = '29AAACX1234F1Z1';
const id = 'bb100000-0000-0000-0000-000000000001';
const actor = 'bb100000-0000-0000-0000-000000000002';
const amounts = { taxableValue: 100, igst: 18, cgst: 0, sgst: 0, cess: 0 };
const emptyAmounts = { taxableValue: 0, igst: 0, cgst: 0, sgst: 0, cess: 0 };
const adjustedRow = {
  code: 'R4A3',
  books: { ...emptyAmounts, igst: 18 },
  autoPopulated: null,
  difference: null,
  hasDifference: false,
  allowedBases: ['RcmOffset'],
};
const url = '/reports/gst/gstr3b?period=' + period;

test('uses quarterly worksheet keys and queues the selected snapshot', async ({ page }) => {
  const requests = await setup(page, 'Filed');
  await page.goto(url);
  await expect(page.getByRole('heading', { name: 'GSTR-3B worksheet' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Filed snapshot' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('button', { name: 'Add adjustment' })).toHaveCount(0);
  await expect(page.getByText('Invoice-1', { exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Open GSTR-2B cases (0)' })).toHaveAttribute('href', '/reports/gst/gstr2b?period=2026-12');
  await expect(page.getByText('Current figures have changed since filing.')).toBeVisible();
  await expect(page.getByText('Unavailable', { exact: true }).first()).toBeVisible();
  await queueDownload(page, 'Download Excel');
  await page.getByRole('button', { name: 'Current figures' }).click();
  await queueDownload(page, 'Download PDF');
  expect(requests.worksheetPeriods).toContain(quarter);
  expect(requests.exports).toEqual([
    { period: quarter, format: 'xlsx', view: 'filed' },
    { period: quarter, format: 'pdf', view: 'current' },
  ]);
});

test('records offset provenance and appends a reversal', async ({ page }) => {
  const requests = await setup(page, 'Open');
  await page.goto(url);
  await page.getByRole('button', { name: 'Add adjustment' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByText('Verified GST offset', { exact: true })).toBeAttached();
  await expect(dialog.getByText(/underlying bill references/)).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled();
  await dialog.getByLabel('Reverse-charge source document').selectOption(id);
  await dialog.getByLabel('GST portal offset reference').fill('RCM-ARN-001');
  await dialog.getByLabel('IGST', { exact: true }).fill('18');
  await dialog.getByLabel('Reason').fill('Portal offset ARN and bill 001');
  await dialog.getByRole('button', { name: 'Save' }).focus();
  await page.keyboard.press('Enter');
  await expect(page.getByText('Portal offset ARN and bill 001')).toBeVisible();
  expect(requests.writes[0]).toMatchObject({
    row: 'R4A3', basis: 'RcmOffset', igst: 18, reason: 'Portal offset ARN and bill 001',
    rcmDocumentId: id, offsetReference: 'RCM-ARN-001',
  });
  expect(requests.writes[0]['operationId']).toMatch(/^[0-9a-f-]{36}$/);

  await page.getByRole('button', { name: 'Reverse adjustment' }).click();
  await dialog.getByLabel('Reason').fill('Incorrect bill reference');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('Incorrect bill reference')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Reverse adjustment' })).toHaveCount(0);
});

async function queueDownload(page: Page, label: string) {
  const queued = page.waitForResponse((response) => response.request().method() === 'POST'
    && new URL(response.url()).pathname === '/api/exports/jobs');
  await page.getByRole('button', { name: label }).click();
  const response = await queued;
  expect(response.ok()).toBe(true);
  expect(response.request().postDataJSON()).toMatchObject({ kind: 'Gstr3b', operationKey: expect.any(String) });
}

async function setup(page: Page, status: 'Open' | 'Filed') {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });
  const start = period + '-01';
  const end = '2026-12-31';
  const worksheets: string[] = [];
  const exports: Array<Record<string, string>> = [];
  const writes: Array<Record<string, unknown>> = [];
  const adjustments: Array<Record<string, unknown>> = [];
  const figures = {
    figuresHash: 'abc123abc123abc123',
    rows: [
      adjustedRow,
      { code: 'R5CompExemptNil', books: { ...emptyAmounts, taxableValue: 50 }, intrastateValue: 100, allowedBases: [] },
    ],
    posRows: [],
    checklist: [{ code: 'RcmOffsetUnverified', count: 1 }],
    statements: [],
    gstr1Source: 'Live',
    onlyInBooks: emptyAmounts,
    openCases: emptyAmounts,
    unregisteredRcm: amounts,
    reclaimSuggestions: [],
    rcmDocuments: [{ id, documentNumber: 'GTA-001', documentDate: '2026-10-01' }],
    rcmReferences: [{ documentNumber: 'Invoice-1', missingNumber: true, missingDate: false }],
  };
  await page.route(/\/api\/gst-returns\/periods\?/, (route) => route.fulfill({ json: {
    fiscalYear: 2026, applicable: true, taxRegime: 'Regular', gstin, filingFrequency: 'Quarterly',
    periods: [{ returnType: 'Gstr3b', periodKind: 'Quarter', period, periodStart: start, periodEnd: end, status }],
  } }));
  await page.route(/\/api\/gst-returns\/gstr3b(?:[/?]|$)/, (route) => {
    const request = route.request();
    const target = new URL(request.url());
    if (request.method() === 'POST') {
      const payload = request.postDataJSON();
      writes.push(payload);
      const adjustment = {
        id: adjustments.length ? actor : id,
        row: 'R4A3', basis: 'RcmOffset', amounts, reason: payload.reason, createdAt: '2026-12-07T12:00:00Z',
        createdBy: actor, reversesAdjustmentId: target.pathname.endsWith('/reverse') ? id : null,
      };
      adjustments.push(adjustment);
      return route.fulfill({ json: adjustment });
    }
    worksheets.push(target.searchParams.get('period') ?? '');
    return route.fulfill({ json: {
      gstin, period: quarter, periodStart: start, periodEnd: end, status,
      current: { ...figures, adjustments },
      filed: status === 'Filed' ? { ...figures, figuresHash: 'fff123fff123fff123', adjustments: [] } : null,
      changedSinceFiling: status === 'Filed', canPrepare: false, canFile: false,
    } });
  });
  await page.route('**/api/exports/jobs', (route) => {
    if (route.request().method() !== 'POST') return route.fallback();
    exports.push(route.request().postDataJSON().parameters);
    return route.fulfill({ status: 202, json: {
      id: crypto.randomUUID(), kind: 'Gstr3b', state: 'Queued', createdAt: '2026-12-07T12:00:00Z',
    } });
  });
  return { worksheetPeriods: worksheets, exports, writes };
}
