import { expect, test } from '@playwright/test';
import { mockExternalRequests } from '../support/audit-page';

const returnId = 'ab000000-0000-0000-0000-000000000009';
const returnPath = `/supplier-returns/${returnId}`;
const billId = 'ab000000-0000-0000-0000-000000000002';
const secondBillId = 'ab000000-0000-0000-0000-000000000007';
const makeLine = (id: string, itemName: string, currentOriginalBillId: string) => ({
  returnLineId: id, currentOriginalBillId, receiptValueId: 'lot-' + id, inventoryBatchId: 'batch-' + id,
  purchaseOrderReceiptLineId: null, itemId: 'item-' + id, quantity: 1, proposedCreditAmount: 105,
  receivedQuantity: 1, effectiveTotalCost: 105, itemName, uqc: 'KGS', sourceReference: null,
  stockTransactionId: 'transaction', acceptedAmount: null, supplierLedgerEntryId: null,
});
const lines = [makeLine('r1', 'Tea', billId), makeLine('r2', 'Coffee', secondBillId)];
const debitNote = {
  number: 'DN-001', businessDate: '2026-12-07', shopName: 'Shop', shopGstin: '29ABCDE1234F1ZS',
  shopStateCode: '29', supplierName: 'Supplier', supplierGstin: '29ABCDE1234F1ZS', supplierStateCode: '29',
  reason: 'Excess stock', total: 210,
  lines: lines.map((line, index) => ({
    returnLineId: line.returnLineId, receiptValueId: line.receiptValueId, description: line.itemName, hsnSac: '0902',
    uqc: 'KGS', quantity: 1, originalBillId: line.currentOriginalBillId, originalDocumentNumber: 'INV-' + (index + 1),
    originalDocumentDate: '2026-12-05', taxableValue: 100, ratePercent: 5, cessRatePercent: 0, igst: 0, cgst: 2.5,
    sgstUtgst: 2.5, cess: 0, total: 105, reverseCharge: false,
  })),
};

test('prints a commercial debit note and accepts separate credits against two originals', async ({ page }) => {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });
  const original = {
    returnId, supplierId: 'ab000000-0000-0000-0000-000000000003', returnNumber: 'RTN-01',
    status: 'PendingSupplierCredit', version: 1, reason: 'Excess stock', shippedAt: '2026-12-07T08:00:00Z',
    businessDate: '2026-12-07', businessTimeZoneId: 'Asia/Kolkata', shopName: 'Shop', supplierName: 'Supplier',
    lines, credit: null, debitNote, creditNotes: [],
  };
  let returnView: object = original;
  await page.route(`**/api${returnPath}**`, async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (pathname.endsWith('/debit-note')) return route.fulfill({ json: debitNote });
    if (pathname.endsWith('/credit')) {
      returnView = {
        ...original, status: 'CreditAccepted',
        lines: lines.map((line) => ({ ...line, acceptedAmount: line.returnLineId === 'r1' ? 105.01 : 105 })),
        credit: { creditId: 'credit-001', acceptedAt: '2026-12-07T08:00:00Z', reason: 'Credit received' },
        creditNotes: [{ id: billId, supplierDocumentNumber: 'CN-001' }, { id: secondBillId, supplierDocumentNumber: 'CN-002' }],
      };
    }
    return route.fulfill({ json: returnView });
  });
  await page.goto(returnPath);
  await page.getByRole('link', { name: 'Print debit note' }).click();
  await expect(page.getByRole('heading', { name: 'Purchase return debit note' })).toBeVisible();
  await expect(page.getByText('DN-001')).toBeVisible();
  await page.goBack();

  const notes = page.locator('app-supplier-return-credit-notes');
  const numbers = notes.getByLabel('Supplier document number', { exact: true });
  const dates = notes.getByLabel('Document date', { exact: true });
  const taxable = notes.getByLabel('Taxable Value', { exact: true });
  await expect(numbers).toHaveCount(2);
  await expect(taxable.first()).toHaveValue('100');
  await expect(notes.getByLabel('Printed GST amount (optional)').first()).toHaveValue('5');
  await notes.getByLabel('Round-off', { exact: true }).first().fill('0.01');
  await expect(notes.getByText('The supplier credit note total must match the accepted credit.')).toBeVisible();
  await page.getByRole('spinbutton', { name: 'Tea', exact: true }).fill('105.01');
  await expect(notes.getByText('The supplier credit note total must match the accepted credit.')).toBeHidden();
  for (const index of [0, 1]) {
    await numbers.nth(index).fill('CN-00' + (index + 1));
    await dates.nth(index).fill('2026-12-07');
    await taxable.nth(index).fill('100');
  }
  await page.locator('textarea[name="creditReason"]').fill('Credit received');

  const write = page.waitForRequest((request) => request.method() === 'POST' && request.url().endsWith('/credit'));
  await page.getByRole('button', { name: 'Accept supplier credit', exact: true }).click();
  const request = (await write).postDataJSON();
  expect(request.creditNotes).toEqual(expect.arrayContaining([
    expect.objectContaining({
      originalBillId: billId, supplierDocumentNumber: 'CN-001', roundOff: 0.01,
      lines: [{ returnLineId: 'r1', taxableValue: 100, taxOverride: 5, cess: 0 }],
    }),
    expect.objectContaining({
      originalBillId: secondBillId,
        supplierDocumentNumber: 'CN-002', lines: [{ returnLineId: 'r2', taxableValue: 100, taxOverride: 5, cess: 0 }],
    }),
  ]));
  await expect(page.getByRole('link', { name: 'CN-001' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'CN-002' })).toBeVisible();
});
