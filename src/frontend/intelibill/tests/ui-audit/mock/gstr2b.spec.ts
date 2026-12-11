import { expect, test, type Page, type Route } from '@playwright/test';
import { mockExternalRequests } from '../support/audit-page';

const period = '2026-11';
const url = `/reports/gst/gstr2b?period=${period}`;
const supplierId = 'bb100000-0000-0000-0000-000000000003';
const billId = 'bb100000-0000-0000-0000-000000000005';
const caseId = 'bb100000-0000-0000-0000-000000000002';
const gstin = '29AAACX1234F1Z1';
const currentImport = {
  id: 'bb100000-0000-0000-0000-000000000001',
  version: 2,
  period,
  documentCount: 1,
  generatedOn: '2026-12-01',
  importedAt: '2026-12-01T12:00:00Z',
  lastMatchedAt: '2026-12-01T12:00:00Z',
  isCurrent: true,
};
const money = { taxable: 100, igst: 18, cgst: 0, sgst: 0, cess: 0, documentValue: 118 };
const portal = {
  id: 'bb100000-0000-0000-0000-000000000004',
  documentNumber: 'INV/0012',
  documentDate: '2026-10-05',
  supplierGstin: gstin,
  supplierName: 'Tea Trading',
  kind: 'Invoice',
  section: 'B2b',
  placeOfSupplyStateCode: '29',
  reverseCharge: false,
  amounts: money,
};
const reportCase = {
  id: caseId,
  period,
  matchKey: 'INV12',
  status: 'Open',
  outcome: 'OnlyIn2B',
  lineId: portal.id,
  supplierGstin: gstin,
  supplierBillId: null,
  version: 10,
};
const raw = '{"data": { "rtnprd": "112026", "amount":9007199254740993 }}';

test('preserves the exact import document on retry and queues both workbooks', async ({ page }) => {
  const fixture = await setup(page, { loseFirstUpload: true });
  await page.goto(url);
  await expect(page.getByRole('heading', { name: 'GSTR-2B reconciliation' })).toBeVisible();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  const file = { name: 'gstr2b.json', mimeType: 'application/json', buffer: Buffer.from(raw) };
  await page.getByLabel('GSTR-2B JSON file').setInputFiles(file);
  const submit = page.getByRole('button', { name: 'Import statement' });
  await submit.focus();
  await page.keyboard.press('Enter');
  await expect.poll(() => fixture.uploads.length).toBe(1);
  await expect(submit).toBeEnabled();

  await page.reload();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByText('Version 3', { exact: false })).toBeVisible();
  await page.getByLabel('GSTR-2B JSON file').setInputFiles(file);
  await submit.click();
  await expect.poll(() => fixture.uploads.length).toBe(2);
  expect(fixture.uploads[0]).toBe(fixture.uploads[1]);
  expect(fixture.uploads[0]).toContain(`"document":${raw}`);

  await page.getByRole('button', { name: 'Summary', exact: true }).click();
  for (const [kind, label] of [['reconciliation', 'Download reconciliation workbook'], ['ims-advice', 'Download IMS advice workbook']]) {
    const queued = page.waitForResponse((response) => response.request().method() === 'POST'
      && new URL(response.url()).pathname === '/api/exports/jobs');
    await page.getByRole('button', { name: label }).click();
    const response = await queued;
    expect(response.ok()).toBe(true);
    expect(response.request().postDataJSON()).toEqual({
      kind: 'Gstr2b',
      operationKey: expect.any(String),
      parameters: { period, kind, format: 'xlsx' },
    });
  }
});

test('shows available case actions and records a keyboard-submitted audit event', async ({ page }) => {
  const fixture = await setup(page);
  await openCase(page);
  const action = page.getByLabel('Case action');
  await expect(action.getByRole('option')).toHaveCount(6);
  await action.selectOption('MarkIneligible');
  await page.getByLabel('Ineligibility reason').selectOption('Section175');
  const submit = page.getByRole('button', { name: 'Save case action' });
  await expect(submit).toBeDisabled();
  await page.getByLabel('Reason', { exact: true }).fill('Blocked credit');
  await submit.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByText('Blocked credit', { exact: true })).toBeVisible();
  expect(fixture.actions).toMatchObject([{
    expectedVersion: 10, action: 'MarkIneligible', ineligibilityReason: 'Section175', reason: 'Blocked credit',
  }]);
});

test('keeps a bookmarked case from opening under a different statement month', async ({ page }) => {
  const fixture = await setup(page);
  const detailsRead = page.waitForResponse((response) => response.url().endsWith('/cases/' + caseId));
  await page.goto('/reports/gst/gstr2b?period=2026-10&case=' + caseId);
  await detailsRead;
  await expect(page.getByText('Could not load reconciliation. Refresh and try again.')).toBeVisible();
  await expect(page.getByLabel('Case action')).toHaveCount(0);
  expect(fixture.actions).toEqual([]);
});

test('records a prefilled supplier bill and returns to confirm linking it to the case', async ({ page }) => {
  const fixture = await setup(page);
  await openCase(page);
  await page.getByLabel('Case action').selectOption('BookNewBill');
  await page.getByRole('button', { name: 'Open supplier bill form' }).click();
  await expect(page).toHaveURL(new RegExp('/supplier-bills/new'));
  await expect(page.getByLabel('Supplier document number', { exact: true })).toHaveValue('INV/0012');
  await expect(page.getByLabel('Document date', { exact: true })).toHaveValue('2026-10-05');
  await expect(page.getByLabel(/^Booking date/)).toHaveValue('2026-11-30');
  await expect(page.getByLabel('Printed bill total', { exact: true })).toHaveValue('118');
  await page.getByRole('button', { name: 'Add line', exact: true }).click();
  await page.getByLabel('Description', { exact: true }).fill('Tea');
  await page.getByLabel('HSN/SAC', { exact: true }).fill('0902');
  await page.getByLabel('Taxable Value', { exact: true }).fill('100');
  await page.getByLabel('Purchase GST rate (%)', { exact: true }).fill('18');
  await page.getByRole('button', { name: 'Record supplier bill', exact: true }).click();
  await expect(page).toHaveURL(new RegExp('case=' + caseId));
  await expect(page.getByText('The supplier bill is recorded.', { exact: false })).toBeVisible();
  expect(fixture.actions).toEqual([]);
  await page.getByLabel('Reason', { exact: true }).fill('Verified paper invoice');
  await page.getByRole('button', { name: 'Save case action' }).click();
  await expect(page.getByText('Verified paper invoice', { exact: true })).toBeVisible();
  expect(fixture.actions).toMatchObject([{ action: 'BookNewBill', supplierBillId: billId, expectedVersion: 10 }]);
});

async function openCase(page: Page) {
  await page.goto(url);
  await page.getByRole('button', { name: 'Cases', exact: true }).click();
  const row = page.getByRole('button', { name: 'INV12', exact: true });
  await row.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { name: 'Case details' })).toBeFocused();
}

async function setup(page: Page, options?: { loseFirstUpload?: boolean }) {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN', preserveLocalStorage: true });
  const uploads: (string | null)[] = [];
  const actions: unknown[] = [];
  let event: Record<string, unknown> | null = null;
  let activeImport = currentImport;

  await page.route(/\/api\/suppliers(\?|$)/, (route) =>
    route.fulfill({ json: [{ supplierId, name: 'Tea Trading', gstin, isActive: true }] }),
  );
  await page.route('**/api/supplier-bills**', (route) => {
    const request = route.request();
    if (request.url().endsWith('/preview')) {
      return route.fulfill({ json: {
        id: billId, ...request.postDataJSON(), totalMatchesEntered: true,
        taxableTotal: 100, cgstTotal: 9, sgstUtgstTotal: 9, igstTotal: 0, cessTotal: 0, payableAmount: 118,
      } });
    }
    return route.fulfill({ json: request.method() === 'POST' ? { id: billId } : { items: [], nextCursor: null } });
  });
  await page.route('**/api/gst-returns/gstr2b/**', (route) => {
    const endpoint = new URL(route.request().url()).pathname.split('/').at(-1);
    switch (endpoint) {
      case 'imports':
        if (route.request().method() === 'GET') return route.fulfill({ json: [activeImport] });
        uploads.push(route.request().postData());
        if (options?.loseFirstUpload && uploads.length === 1) {
          activeImport = { ...currentImport, id: 'bb100000-0000-0000-0000-000000000006', version: 3 };
          return route.abort('failed');
        }
        return route.fulfill({ json: activeImport });
      case 'summary':
        return route.fulfill({ json: {
          period, recipientGstin: gstin, currentImport: activeImport,
          counts: { Matched: 0, MatchedWithDifference: 0, OnlyIn2B: 1, OnlyInBooks: 0, DuplicateIn2B: 0, GstinMismatch: 0 },
          portalTotals: money, bookTotals: money, openCaseCount: event ? 0 : 1,
          booksChanged: true, imsCounts: { Accept: 0, Reject: 0, Pending: 1, NoAction: 0 }, filed: false,
        } });
      case 'matches':
        return pageResult(route, []);
      case 'cases':
        return pageResult(route, [reportCase]);
      case caseId:
        return route.fulfill({ json: {
          ...reportCase, portal, books: null, portalChoices: [portal], differences: 'Taxable, Igst', deltas: money,
          availableActions: event ? [] : ['LinkToBill', 'BookNewBill', 'MarkIneligible', 'Defer', 'FlagSupplier'],
          events: event ? [event] : [],
        } });
      case 'actions': {
        const body = route.request().postDataJSON();
        actions.push(body);
        event = { id: 'event1', action: body.action, reason: body.reason, occurredAt: '2026-12-01T12:00:00Z' };
        return route.fulfill({ json: { ...reportCase, status: 'Resolved' } });
      }
      default:
        return route.fulfill({ status: 404 });
    }
  });
  await page.route('**/api/exports/jobs', (route) => route.request().method() === 'POST'
    ? route.fulfill({ status: 202, json: {
      id: crypto.randomUUID(), kind: 'Gstr2b', state: 'Queued', createdAt: '2026-12-01T12:00:00Z',
    } })
    : route.fallback());
  return { uploads, actions };
}

function pageResult(route: Route, items: readonly unknown[]) {
  return route.fulfill({ json: { page: 1, pageSize: 25, total: items.length, items } });
}
