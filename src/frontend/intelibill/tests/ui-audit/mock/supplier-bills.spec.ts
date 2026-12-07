import { expect, test, type Page } from '@playwright/test';
import type { SupplierBillDetail, SupplierBillPreviewRequest, SupplierBillRecordRequest, UnbilledReceiptLot } from '@intelibill/api';

import { mockExternalRequests } from '../support/audit-page';

const supplierId = 'ab000000-0000-0000-0000-000000000001';
const billId = 'ab000000-0000-0000-0000-000000000002';
const lotId = 'ab000000-0000-0000-0000-000000000003';
const orderId = 'ab000000-0000-0000-0000-000000000007';
const receiptId = 'ab000000-0000-0000-0000-000000000009';
const olderLotId = 'ab000000-0000-0000-0000-000000000010';
const lot: UnbilledReceiptLot = {
  receiptValueId: lotId,
  itemId: 'ab000000-0000-0000-0000-000000000004',
  description: 'Tea carton',
  hsnSac: '0902',
  uqc: 'KGS',
  quantity: 2.5,
  totalCost: 100,
  receiptDate: '2026-12-05',
};
const olderLot: UnbilledReceiptLot = { ...lot, receiptValueId: olderLotId, description: 'Older rice lot' };

test('records a receipt-linked reverse-charge bill and voids it from detail', async ({ page }, testInfo) => {
  const mock = await setup(page);
  await page.goto(`/supplier-bills/new?supplierId=${supplierId}&pickLots=1`);
  const picker = page.getByRole('dialog', { name: 'Unbilled receipts' });
  await picker.getByRole('checkbox', { name: /Tea carton/ }).check();
  await picker.getByRole('button', { name: 'Add selected lots (1)' }).click();
  await page.getByLabel('Supplier document number', { exact: true }).fill('INV-101');
  await page.getByLabel('Document date', { exact: true }).fill('2026-12-06');
  await page.getByLabel('Reverse charge applies').check();
  await page.getByLabel('External self-invoice number').fill('SELF/12');
  await page.getByLabel('External self-invoice date').fill('2026-12-07');
  await page.getByLabel('Taxable Value', { exact: true }).fill('100');
  await page.getByLabel('Purchase GST rate (%)', { exact: true }).fill('5');
  await page.getByLabel('Printed bill total').fill('105');
  await expect(page.getByText('The printed total differs from the calculated bill total.')).toBeVisible();
  await page.getByLabel('Printed bill total').fill('100');

  const record = page.getByRole('button', { name: 'Record supplier bill', exact: true });
  await expect(record).toBeEnabled();
  if (testInfo.project.name === 'chromium-desktop') {
    await page.screenshot({ path: testInfo.outputPath('bill-entry-desktop.png'), fullPage: true });
  }
  await record.click();
  await expect(page).toHaveURL(new RegExp('/supplier-bills/' + billId));
  expect(mock.writes[0]).toMatchObject({
    supplierId,
    externalSelfInvoiceNumber: 'SELF/12',
    externalSelfInvoiceDate: '2026-12-07',
    lines: [{ receiptValueId: lotId, ratePercent: 5, quantity: 2.5 }],
  });
  expect(mock.writes[0]?.operationKey).toBeTruthy();
  await expect(page.getByRole('heading', { name: 'INV-101' })).toBeVisible();
  await expect(page.getByText('SELF/12')).toBeVisible();

  await page.getByRole('button', { name: 'Void bill', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Void bill' });
  await dialog.getByRole('textbox').fill('Entered against the wrong document');
  await dialog.getByRole('button', { name: 'Void bill' }).click();
  await expect(page.getByText('Voided', { exact: true })).toBeVisible();
  await page.goto('/supplier-bills');
  await expect(page.getByRole('link', { name: 'INV-101' })).toBeVisible();
  await page.getByRole('combobox', { name: 'Status', exact: true }).selectOption('Recorded');
  await expect(page.getByText('No supplier bills match these filters.')).toBeVisible();
});

test('uses exact receipt IDs for deep links and loads additional PO lots in the picker', async ({ page }) => {
  const mock = await setup(page);
  await page.goto(`/supplier-bills/new?supplierId=${supplierId}&lotIds=${olderLotId}&purchaseOrderReceiptId=${receiptId}`);
  await expect(page.getByLabel('Description', { exact: true })).toHaveValue(olderLot.description);
  expect(mock.lotQueries.some((query) =>
    query.get('purchaseOrderReceiptId') === receiptId && query.get('receiptValueIds') === olderLotId,
  )).toBe(true);

  await page.goto(`/supplier-bills/new?supplierId=${supplierId}&purchaseOrderId=${orderId}&pickLots=1`);
  const picker = page.getByRole('dialog', { name: 'Unbilled receipts' });
  await picker.getByRole('checkbox', { name: /Tea carton/ }).check();
  await picker.getByRole('button', { name: 'Load more receipt lots' }).click();
  await picker.getByRole('checkbox', { name: /Older rice lot/ }).check();
  expect(mock.lotQueries.some((query) =>
    query.get('purchaseOrderId') === orderId && query.get('cursor') === lotId,
  )).toBe(true);
  await picker.getByRole('button', { name: 'Add selected lots (2)' }).click();
  await expect(page.getByLabel('Description', { exact: true }).nth(1)).toHaveValue(olderLot.description);
});

async function setup(page: Page) {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });
  const writes: SupplierBillRecordRequest[] = [];
  const lotQueries: URLSearchParams[] = [];
  let saved: SupplierBillDetail | null = null;

  await page.route(/\/api\/suppliers(\?|$)/, (route) =>
    route.fulfill({ json: [{ supplierId, name: 'Tea Trading' }] }),
  );
  await page.route('**/api/supplier-bills**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.pathname.endsWith('/unbilled-lots/page')) {
      const query = url.searchParams;
      lotQueries.push(query);
      const exact = query.get('receiptValueIds');
      const oldest = exact?.includes(olderLotId) || query.get('cursor') === lotId;
      return route.fulfill({ json: { items: [oldest ? olderLot : lot], nextCursor: oldest ? null : lotId } });
    }
    if (url.pathname.endsWith('/preview')) return route.fulfill({ json: preview(request.postDataJSON()) });
    if (url.pathname.endsWith('/void') && saved) {
      saved = {
        ...saved,
        status: 'Voided',
        voidedAt: '2026-12-07T08:00:00Z',
        voidReason: request.postDataJSON().reason,
      };
      return route.fulfill({ json: { id: billId } });
    }
    if (request.method() === 'POST') {
      const body: SupplierBillRecordRequest = request.postDataJSON();
      writes.push(body);
      saved = preview(body);
      return route.fulfill({ json: { id: billId } });
    }
    if (url.pathname.endsWith(billId) && saved) return route.fulfill({ json: saved });

    const status = url.searchParams.get('status');
    const items = saved && (!status || saved.status === status) ? [saved] : [];
    return route.fulfill({ json: { items, nextCursor: null } });
  });

  return { writes, lotQueries };
}

function preview(request: SupplierBillPreviewRequest): SupplierBillDetail {
  const subTotal = request.reverseCharge ? 100 : 105;
  return {
    id: billId,
    supplierId,
    supplierLegalName: 'Tea Trading',
    documentType: request.documentType,
    source: request.lines.some((line) => line.receiptValueId) ? 'ReceiptLots' : 'Standalone',
    supplierDocumentNumber: request.supplierDocumentNumber,
    supplierDocumentDate: request.supplierDocumentDate,
    bookingDate: '2026-12-07',
    returnPeriod: 202612,
    documentTotal: subTotal,
    payableAmount: subTotal,
    payableEffect: 'NotPosted',
    status: 'Recorded',
    reverseCharge: request.reverseCharge,
    fiscalYearStart: '2026-04-01',
    originalBillId: null,
    originalDocumentNumber: null,
    originalDocumentDate: null,
    supplierGstin: '29ABCDE1234F1ZS',
    supplierStateCode: '29',
    supplierRegistrationType: 'Regular',
    recipientGstin: '29AAPFU0939F1ZV',
    recipientStateCode: '29',
    recipientTaxRegime: 'Regular',
    placeOfSupplyStateCode: '29',
    isInterstate: false,
    taxableTotal: 100,
    igstTotal: 0,
    cgstTotal: 2.5,
    sgstUtgstTotal: 2.5,
    cessTotal: 0,
    roundOff: 0,
    notes: null,
    externalSelfInvoiceNumber: request.externalSelfInvoiceNumber,
    externalSelfInvoiceDate: request.externalSelfInvoiceDate,
    voidedAt: null,
    voidReason: null,
    totalMatchesEntered: request.documentTotal === subTotal,
    lines: request.lines.map((line, index) => ({
      ...line, id: `line-${index}`, lineNumber: index + 1, igst: 0, cgst: 2.5, sgstUtgst: 2.5,
      isUtgst: false, cess: 0, lineTotal: subTotal, itcIgst: 0, itcCgst: 2.5, itcSgstUtgst: 2.5, itcCess: 0,
    })),
  };
}
