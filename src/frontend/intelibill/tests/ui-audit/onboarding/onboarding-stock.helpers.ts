import { requiredValue } from '../../helpers/required-value';
import { expect, type Page } from './onboarding-fixture';

export const product = 'Onboarding Rice';

// Keep the real server response before the UI reloads or opens the issued document.
export async function postAndRead<T>(page: Page, path: string, submit: () => Promise<void>): Promise<T> {
  const pattern = `**${path}`;
  let body: T | undefined;
  await page.route(pattern, async (route) => {
    if (route.request().method() !== 'POST') return route.fallback();
    const upstream = await route.fetch({ maxRedirects: 0 });
    body = await upstream.json() as T;
    await route.fulfill({ response: upstream });
  });
  try {
    const [response] = await Promise.all([
      page.waitForResponse((r) => new URL(r.url()).pathname === path && r.request().method() === 'POST'),
      submit(),
    ]);
    expect(response.ok()).toBeTruthy();
    if (body === undefined) throw new Error(`No JSON response captured for POST ${path}`);
    return body;
  } finally {
    await page.unroute(pattern);
  }
}

export async function receiveOpeningStock(page: Page): Promise<{ itemId: string; batchId: string }> {
  await page.getByRole('link', { name: 'Receive stock' }).click();
  let hsnLookups = 0;
  const countLookup = (request: { url(): string }) => {
    if (new URL(request.url()).pathname === '/api/hsn/lookup') hsnLookups++;
  };
  page.on('request', countLookup);
  await page.route('**/api/items/details?*', route => route.fulfill({ json: {
    name: product,
    description: 'Barcode catalogue details',
    uom: 'kg',
    costPrice: 118,
    mrp: 200,
    salesPrice: 145,
    taxRatePercent: 18,
    taxIncluded: true,
    purchaseTaxIncluded: true,
    hsnCode: '10063020',
  } }));
  const lookup = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/items/details');
  await page.locator('app-inventory-barcode-field input').fill('821000110014');
  await page.locator('#batch-quantity').focus();

  await lookup;
  await expect(page.locator('#batch-item-name')).toHaveValue(product);
  await expect(page.locator('#batch-uom')).toHaveValue('kg');
  await page.locator('#batch-item-name').focus();
  await page.locator('#batch-quantity').focus();
  await page.locator('#batch-quantity').fill('2.5');
  await page.locator('button.optional-details-toggle').click();
  await page.locator('input[formcontrolname="batchNumber"]').fill('onboarding-lot');
  await page.locator('#batch-purchase-cost').fill('295');
  await page.locator('#batch-mrp').fill('200');
  await page.locator('#batch-sales-price').fill('145');
  await expect(page.locator('#batch-tax-rate, select[formcontrolname="taxIncluded"]')).toHaveCount(0);
  await page.getByTestId('purchase-tax-mode').selectOption({ label: 'With Tax' });
  await expect(page.locator('.barcode-loading-overlay')).toHaveCount(0);
  await page.getByRole('button', { name: 'Add Row', exact: true }).click();
  const saved = page.waitForResponse((response) =>
    new URL(response.url()).pathname === '/api/inventory/inbound/batch' && response.request().method() === 'POST',
  );
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  const response = await saved;
  expect(response.ok()).toBeTruthy();
  expect(response.request().postDataJSON().items[0]).toMatchObject({
    hsnCode: null, taxRatePercent: 0, taxIncluded: false, purchaseTaxIncluded: true,
    totalPurchaseCost: 295, salesPrice: 145,
  });
  const result = await response.json();
  expect(result.successCount).toBe(1);
  expect(hsnLookups).toBe(0);
  page.off('request', countLookup);
  await page.unroute('**/api/items/details?*');
  return { itemId: result.succeeded[0].result.itemId, batchId: result.succeeded[0].result.inventoryBatchId };
}

export async function editOpeningLot(page: Page, origin: string, batchId: string): Promise<void> {
  const profile = page.waitForResponse(r => /\/api\/shops\/[\da-f-]{36}$/.test(new URL(r.url()).pathname));
  await page.goto(origin + '/inventory/batches');
  await profile;
  const row = page.getByRole('row').filter({ hasText: 'onboarding-lot' });
  await row.getByRole('button', { name: 'Actions' }).click();
  await page.getByRole('menuitem', { name: 'Edit prices & details' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit prices & details' });
  await expect(dialog.locator('#editTaxRate, #editSalesTaxMode')).toHaveCount(0);
  await dialog.locator('#editSalesPrice').fill('150');
  const edited = page.waitForResponse(r => r.request().method() === 'PUT'
    && new URL(r.url()).pathname === `/api/inventory/batches/${batchId}/prices`);
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  const result = await edited;
  expect(result.ok()).toBeTruthy();
  expect(result.request().postDataJSON()).toMatchObject({ salesPrice: 150, taxRatePercent: 18, taxIncluded: false });
  await expect(dialog).toBeHidden();
}

export async function receiveSingleLotAndPurchaseOrder(
  page: Page, origin: string, itemId: string,
): Promise<void> {
  const pending = page.waitForRequest(r => new URL(r.url()).pathname === '/api/purchase-orders');
  await page.goto(origin + '/inventory/purchase-orders');
  const authorization = await (await pending).headerValue('authorization');
  expect(authorization).toBeTruthy();
  const headers = { authorization: requiredValue(authorization) };
  const supplierResponse = await page.request.post(origin + '/api/suppliers', { headers, data: {
    name: 'Rice Supplier', address: '42 MG Road', city: 'Bengaluru', stateCode: '29', pin: '560001', isActive: true,
  } });
  expect(supplierResponse.ok(), await supplierResponse.text()).toBeTruthy();
  const { supplierId } = await supplierResponse.json();
  const single = await page.request.post(origin + '/api/inventory/inbound', { headers, data: {
    itemName: product, barcode: '821000110014', uom: 'kg', batchNumber: 'single-lot', quantity: 1,
    totalPurchaseCost: 118, mrp: 200, salesPrice: 150, taxRatePercent: 18, taxIncluded: true, purchaseTaxIncluded: true,
    hsnCode: '10063020', supplierId, referenceNumber: 'Supplier-118',
  } });
  expect(single.ok()).toBeTruthy();
  expect(await single.json()).toMatchObject({ itemId, batchQuantity: 1 });
  const draft = await page.request.post(origin + '/api/purchase-orders', { headers, data: {
    supplierId, lines: [{ itemId, description: product, expectedQuantity: 1, unitCost: 118 }],
  } });
  expect(draft.ok()).toBeTruthy();
  const { purchaseOrderId } = await draft.json();
  const placed = await page.request.post(origin + `/api/purchase-orders/${purchaseOrderId}/place`, { headers, data: {} });
  expect(placed.ok()).toBeTruthy();
  await receivePurchaseOrderLot(page, origin, purchaseOrderId);
}

async function receivePurchaseOrderLot(page: Page, origin: string, purchaseOrderId: string): Promise<void> {
  await page.goto(origin + `/inventory/purchase-orders/${purchaseOrderId}`);
  const open = page.getByRole('button', { name: 'Receive', exact: true });
  await open.click();
  const dialog = page.getByRole('dialog', { name: 'Receive Purchase Order' });
  await expect(dialog.locator('input[formcontrolname="totalPurchaseCost"]')).toHaveValue('118');
  await expect(dialog.locator('input[formcontrolname="taxRatePercent"], input[formcontrolname="taxIncluded"]')).toHaveCount(0);
  await dialog.locator('input[formcontrolname="batchNumber"]').fill('po-lot');
  await dialog.locator('input[formcontrolname="mrp"]').fill('200');
  await dialog.locator('input[formcontrolname="salesPrice"]').fill('150');
  await dialog.locator('input[formcontrolname="purchaseTaxIncluded"]').check();
  await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(dialog).toBeHidden();
  await open.click();
  await expect(dialog.locator('input[formcontrolname="salesPrice"]')).toHaveValue('150');
  await expect(dialog.locator('input[formcontrolname="purchaseTaxIncluded"]')).toBeChecked();
  const path = `/api/purchase-orders/${purchaseOrderId}/receipts`;
  const received = page.waitForRequest(r => new URL(r.url()).pathname === path && r.method() === 'POST');
  await postAndRead(page, path, () => dialog.getByRole('button', { name: 'Receive', exact: true }).click());
  expect((await received).postDataJSON().lines[0]).toMatchObject({
    batchNumber: 'po-lot', totalPurchaseCost: 118, salesPrice: 150, taxRatePercent: 0, taxIncluded: false, purchaseTaxIncluded: true,
  });
}
