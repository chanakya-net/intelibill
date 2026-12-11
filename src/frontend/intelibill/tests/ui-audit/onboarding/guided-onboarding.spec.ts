import { randomUUID } from 'node:crypto';
import { writeFile } from 'node:fs/promises';
import type { InvoiceDocument } from '../../../src/app/features/sales/services/sale.models';
import { readAll, readQueueRows, type LeaseRow } from '../release/offline-permit-finalization-fixture';
import { test, expect, type Page } from './onboarding-fixture';

const password = 'Fixture-merchant-42!';
const product = 'Onboarding Rice';
const issuedInvoiceVersion = 3;

async function openSetup(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Switch active shop' }).click();
  await page.getByRole('menuitem', { name: 'Shop setup' }).click();
  await expect(page.getByRole('heading', { name: 'Shop setup', exact: true })).toBeVisible();
}

// Keep the real server response before the UI reloads or opens the issued document.
async function postAndRead<T>(page: Page, path: string, submit: () => Promise<void>): Promise<T> {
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

async function createShop(page: Page, name: string, regime: 'Unregistered' | 'Regular' = 'Unregistered'): Promise<string> {
  await page.getByTestId('create-gst-unregistered').check();
  await page.getByTestId('create-gst-continue').click();
  await expect(page.locator('form:not([inert])').filter({ has: page.locator('#shop-name') })).toBeVisible();
  await page.locator('#shop-name').fill(name);
  await page.locator('#shop-address').fill('42 MG Road');
  await page.locator('#shop-city').fill('Bengaluru');
  await page.locator('#shop-state').fill('Karnataka');
  await page.locator('#shop-pincode').fill('560001');
  await page.getByTestId('create-continue-tax').click();
  await page.locator('#create-shop-state-code').selectOption('29');
  await page.locator(`[data-regime="${regime}"]`).click();
  if (regime === 'Regular') {
    await page.locator('#shop-gst').fill('29ABCDE1234F1ZW');
    await page.locator('#create-shop-einvoice-input').selectOption('BelowThreshold');
  }
  await page.locator('.create-advanced-summary').click();
  await page.locator('#create-shop-series').fill('R');
  const scope = await postAndRead<{ activeShopId: string }>(
    page,
    '/api/shops',
    () => page.getByRole('button', { name: 'Create Shop', exact: true }).click(),
  );
  await expect(page).toHaveURL(/\/shops\/setup$/);
  await expect(page.getByRole('heading', { name: 'Shop setup', exact: true })).toBeVisible();
  return scope.activeShopId;
}

async function receiveOpeningStock(page: Page): Promise<{ itemId: string; batchId: string }> {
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

async function editOpeningLot(page: Page, origin: string, batchId: string): Promise<void> {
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

async function receiveSingleLotAndPurchaseOrder(
  page: Page, origin: string, itemId: string,
): Promise<void> {
  const pending = page.waitForRequest(r => new URL(r.url()).pathname === '/api/purchase-orders');
  await page.goto(origin + '/inventory/purchase-orders');
  const authorization = await (await pending).headerValue('authorization');
  expect(authorization).toBeTruthy();
  const headers = { authorization: authorization! };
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

async function receiveAndSellRegularStock(page: Page, origin: string): Promise<void> {
  await page.route('**/api/hsn/lookup', route => route.fulfill({ json: {
    suggestions: [{ hsnCode: '10063020', gstRate: 18 }],
  } }));
  await page.getByRole('link', { name: 'Receive stock' }).click();
  await page.locator('app-inventory-barcode-field input').fill('821000110015');
  const lookedUp = page.waitForResponse(r => new URL(r.url()).pathname === '/api/hsn/lookup');
  await page.locator('#batch-item-name').fill('Regular Rice');
  await page.locator('#batch-quantity').focus();
  await lookedUp;
  await page.locator('button.optional-details-toggle').click();
  await page.locator('#batch-purchase-cost').fill('85');
  await page.locator('#batch-mrp').fill('200');
  await page.locator('#batch-sales-price').fill('100');
  await expect(page.locator('#batch-tax-rate')).toHaveValue('18');
  await page.locator('select[formcontrolname="taxIncluded"]').selectOption({ label: 'Without Tax' });
  await page.getByRole('button', { name: 'Add Row', exact: true }).click();
  const saved = page.waitForRequest(r => new URL(r.url()).pathname === '/api/inventory/inbound/batch' && r.method() === 'POST');
  await postAndRead(page, '/api/inventory/inbound/batch', () => page.getByRole('button', { name: 'Save', exact: true }).click());
  expect((await saved).postDataJSON().items[0]).toMatchObject({
    hsnCode: '10063020', taxRatePercent: 18, taxIncluded: false, salesPrice: 100,
  });
  await page.unroute('**/api/hsn/lookup');
  await page.goto(origin + '/sales/new');
  await page.getByRole('combobox', { name: 'Search products' }).fill('Regular Rice');
  const priced = await postAndRead<{ totalAmount: number; totalTaxAmount: number }>(
    page, '/api/sales/preview', () => page.locator('app-batch-search-bar').getByRole('button', { name: /Search$/ }).click(),
  );
  expect(priced).toMatchObject({ totalAmount: 118, totalTaxAmount: 18 });
  await page.getByRole('spinbutton', { name: 'Paid Amount' }).fill('118');
  const sale = await postAndRead(page, '/api/sales', () => page.getByRole('button', { name: /Record Sale$/ }).click());
  expect(sale).toMatchObject({ totalAmount: 118, totalTaxAmount: 18, document: { documentType: 'TaxInvoice' } });
}

test('verified owner previews a nonfiscal receipt and issues the first real cash receipt', async ({ page, context, onboarding }, testInfo) => {
  const email = `onboarding-${randomUUID()}@example.test`;
  await test.step('Verify enrollment through the real account flow', async () => {
    await page.goto(`${onboarding.origin}/register`);
    await page.locator('#email').fill(email);
    const requested = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/auth/enrollment/email/request');
    await page.getByRole('button', { name: 'Send verification email' }).click();
    expect((await requested).ok()).toBeTruthy();
    const { challengeId, token } = await onboarding.mailbox(email);
    const proof = new URLSearchParams({ purpose: 'enrollment', challengeId, token });
    await page.goto(`${onboarding.origin}/auth/verify-email#${proof}`);
    await page.locator('#first-name').fill('Merchant');
    await page.locator('#last-name').fill('Owner');
    await page.locator('#chosen-password').fill(password);
    await page.locator('#confirm-password').fill(password);
    await page.getByRole('button', { name: 'Complete account setup' }).click();
    await expect(page.getByRole('heading', { name: 'Does your shop have a GST number?' })).toBeVisible();
  });

  const { shop, stock } = await test.step('Receive stock from a barcode and edit its final selling price', async () => {
    const id = await createShop(page, 'Onboarding Market');
    await expect(page.getByText('Add an active product or service with a usable price and tax rate.').first()).toBeVisible();
    const opening = await receiveOpeningStock(page);
    await onboarding.seedLegacyBatchRate(id, opening.batchId);
    await editOpeningLot(page, onboarding.origin, opening.batchId);
    await openSetup(page);
    await expect(page.getByRole('heading', { name: 'Ready to start billing' })).toBeVisible();
    await expect(page.locator('[data-step="bank"]')).toContainText('Optional');
    return { shop: id, stock: opening };
  });

  await test.step('Resume after reload and after signing in again', async () => {
    await page.reload();
    await expect(page.getByRole('heading', { name: 'Ready to start billing' })).toBeVisible();
    await page.getByRole('button', { name: 'Continue later' }).click();
    await expect(page).toHaveURL(/\/dashboard$/);
    await page.getByRole('button', { name: 'Open profile menu' }).click();
    await page.getByText('Logout', { exact: true }).click();
    await expect(page).toHaveURL(/\/login$/);
    await page.locator('input[formcontrolname="identifier"]').fill(email);
    await page.getByRole('textbox', { name: 'Password', exact: true }).fill(password);
    await page.locator('form button[type="submit"]').click();
    await expect(page).toHaveURL(/\/dashboard$/);
    await openSetup(page);
    await expect(page.getByRole('heading', { name: 'Ready to start billing' })).toBeVisible();
  });

  const before = await onboarding.snapshot(shop);
  expect(before.sales).toBe(0);
  expect(before.sequences).toBeNull();
  await test.step('Preview both formats and verify unchanged posting facts', async () => {
    await page.getByRole('link', { name: 'Preview sample receipt' }).click();
    await expect(page.getByText('SAMPLE — NOT A VALID INVOICE')).toBeVisible();
    for (const format of ['A4', 'Thermal (80 mm)']) {
      await page.getByRole('button', { name: format, exact: true }).click();
      for (const width of [390, 1280]) {
        await page.setViewportSize({ width, height: 900 });
        await page.emulateMedia({ media: 'print' });
        const receipt = page.getByRole('article');
        await expect(receipt).toContainText('Onboarding Market');
        await expect(receipt).toContainText(product);
        await expect(receipt).toContainText('1 KGS');
        await expect(receipt).toContainText('150.00');
        await expect(receipt).toContainText('not registered under GST');
        await expect(receipt).not.toContainText('Total Tax');
        await expect(receipt).toContainText('SAMPLE — NOT A VALID INVOICE');
        await expect(receipt).not.toContainText(/Invoice Number|R\/\d+\/\d+/i);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
        await page.emulateMedia({ media: 'screen' });
      }
    }
    await page.reload();
    await expect(page.getByText('SAMPLE — NOT A VALID INVOICE')).toBeVisible();
    expect(await onboarding.snapshot(shop)).toEqual(before);
    await page.getByRole('link', { name: 'Back to shop setup' }).click();
    await expect(page.locator('[data-step="sample"]')).toContainText('Optional');
  });

  await test.step('Post exactly one real checkout and display its issued receipt', async () => {
    await page.getByRole('button', { name: 'Start billing', exact: true }).click();
    await expect(page).toHaveURL(/\/sales\/new$/);
    await page.getByRole('combobox', { name: 'Search products' }).fill(product);
    const previewRequest = page.waitForRequest((request) =>
      new URL(request.url()).pathname === '/api/sales/preview' && request.method() === 'POST',
    );
    const preview = await postAndRead<{ totalAmount: number; totalTaxAmount: number }>(
      page,
      '/api/sales/preview',
      () => page.locator('app-batch-search-bar').getByRole('button', { name: /Search$/ }).click(),
    );
    await expect(page.getByRole('heading', { name: 'Cart (1)' })).toBeVisible();
    expect((await previewRequest).postDataJSON().items[0].taxRatePercent).toBe(18);
    expect(preview).toMatchObject({ totalAmount: 150, totalTaxAmount: 0 });
    await page.getByRole('button', { name: /advanced editing/i }).click();
    await expect(page.getByRole('spinbutton', { name: /tax rate/i })).toHaveCount(0);
    await page.getByRole('spinbutton', { name: 'Paid Amount' }).fill('150');
    await expect(page.getByText('Gross trading profit', { exact: true })).toBeVisible();
    const sale = await postAndRead<{
      invoiceNumber: string;
      totalAmount: number;
      totalTaxAmount: number;
      document: { version: number; documentType: string; declarations: string[] };
    }>(
      page,
      '/api/sales',
      () => page.getByRole('button', { name: /Record Sale$/ }).click(),
    );
    expect(sale.invoiceNumber).toMatch(/^R\/\d{4}\/000001$/);
    expect(sale.totalAmount).toBe(150);
    expect(sale.totalTaxAmount).toBe(0);
    expect(sale.document).toMatchObject({
      version: issuedInvoiceVersion, documentType: 'Receipt', declarations: ['NotRegisteredUnderGst'],
    });
    const confirmation = page.getByRole('dialog');
    await expect(confirmation).toContainText(sale.invoiceNumber);
    for (const format of ['A4', 'Thermal']) {
      const printed = page.waitForEvent('popup');
      await confirmation.getByRole('button', { name: 'Print ' + format }).click();
      const receipt = await printed;
      const issuedDocument = receipt.locator('app-sale-invoice-' + format.toLowerCase()).getByRole('article');
      await expect(issuedDocument).toContainText(sale.invoiceNumber);
      await expect(issuedDocument).toContainText('Onboarding Market');
      await expect(issuedDocument).toContainText(product);
      await expect(issuedDocument).toContainText('1 KGS');
      await expect(issuedDocument).toContainText('150.00');
      await expect(issuedDocument).toContainText('not registered under GST');
      await expect(issuedDocument).not.toContainText(/SAMPLE|Total Tax/);
      await receipt.close();
    }
    const after = await onboarding.snapshot(shop);
    expect(after.sales).toBe(1);
    expect(after.saleItems).toBe(1);
    expect(after.saleDocuments?.[0].number).toBe(sale.invoiceNumber);
    expect(after.saleDocuments?.[0].document.version).toBe(issuedInvoiceVersion);
    expect(after.sequences?.[0].next_number).toBe(2);
    expect(after.batches?.[0][1]).toBe(1.5);
    expect(after.aggregate?.[0][1]).toBe(1.5);
    expect(after.stockTransactions).toBe(before.stockTransactions + 1);
  });

  await test.step('Issue the same receipt disconnected and post it once on reconnect', async () => {
    const onlineState = await onboarding.snapshot(shop);
    await page.getByRole('dialog').getByRole('button', { name: /Done$/ }).click();
    await onboarding.enableOfflineAuthority(shop);
    await page.goto(`${onboarding.origin}/sales/new`);

    const toggle = page.locator('.offline-sales-toggle');
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-pressed', 'true', { timeout: 60_000 });
    await expect.poll(async () => {
      const leases = await readAll<LeaseRow>(page, 'intelibill-invoice-leases', 'invoice-leases');
      return leases.some(row => typeof row.lease?.offlinePermit?.['signedPermit'] === 'string');
    }).toBe(true);

    await context.setOffline(true);
    await page.reload();
    const search = page.getByRole('combobox', { name: 'Search products' });
    await search.fill(product);
    await page.locator('app-batch-search-bar').getByRole('button', { name: /Search$/ }).click();
    const picker = page.getByRole('dialog', { name: /Select a Batch/i });
    const cart = page.getByRole('heading', { name: 'Cart (1)' });
    await expect(picker.or(cart).first()).toBeVisible();
    if (await picker.isVisible()) {
      await picker.locator('.batch-option').first().click();
      await picker.getByRole('button', { name: /Add to Cart$/i }).click();
    }
    await expect(cart).toBeVisible();
    await expect.poll(async () => {
      const drafts = await readAll<{ items: unknown[] }>(page, 'intelibill-sales-cart', 'sales-cart-by-owner');
      return drafts.some((draft) => draft.items.length === 1);
    }).toBe(true);
    await page.reload();
    await expect(cart).toBeVisible();
    const summary = page.locator('app-cart-checkout-summary').filter({ visible: true });
    await expect(summary).toContainText('150.00');
    await expect(summary).not.toContainText('Total Tax');
    await page.getByRole('spinbutton', { name: 'Paid Amount' }).fill('150');
    await summary.getByRole('button').last().click();
    const confirmation = page.getByRole('dialog', { name: 'Sale Queued' });
    await expect(confirmation).toBeVisible();
    const rows = await readQueueRows(page);
    expect(rows).toHaveLength(1);
    const row = rows[0];
    const issued = row.payload['document'] as InvoiceDocument;
    expect(row).toMatchObject({ shopId: shop, status: 'Pending' });
    expect(row.payload['pricing'].totals).toMatchObject({ grandTotal: 150, totalTax: 0, paidAmount: 150 });
    expect(issued).toMatchObject({
      documentType: 'Receipt', number: row.invoiceNumber,
      lines: [{ quantity: 1, hsnOrSac: null, lineTotal: 150 }],
      totals: { invoiceTotal: 150, totalTax: 0 },
    });
    await expect(confirmation).toContainText(row.invoiceNumber);
    expect((await onboarding.snapshot(shop)).sales).toBe(onlineState.sales);

    const print = await context.newPage();
    await print.goto(`${onboarding.origin}/sales/${row.payload['clientSaleId']}/print?template=thermal&offline=1`);
    const thermal = print.locator('app-sale-invoice-thermal').getByRole('article');
    await expect(thermal).toContainText(row.invoiceNumber);
    await expect(thermal).toContainText('not registered under GST');
    await expect(thermal).not.toContainText('Total Tax');
    await print.close();

    const sync = page.waitForResponse(response => new URL(response.url()).pathname === '/api/sales/offline-sync');
    await context.setOffline(false);
    const synced = await sync;
    expect(synced.ok()).toBeTruthy();
    expect((await synced.json()).results[0]).toMatchObject({ status: 'created', invoiceNumber: row.invoiceNumber });
    const after = await onboarding.snapshot(shop);
    const posted = after.saleDocuments?.find(sale => sale.number === row.invoiceNumber);
    expect(posted).toMatchObject({ paidAmount: 150, totalAmount: 150, totalTaxAmount: 0 });
    const postedDocument = posted?.document as InvoiceDocument | undefined;
    expect(postedDocument).toMatchObject({ ...issued, issuedAt: expect.any(String) });
    expect(Date.parse(postedDocument!.issuedAt)).toBe(Date.parse(issued.issuedAt));
    expect(after.sales).toBe(onlineState.sales + 1);
    expect(after.saleItems).toBe(onlineState.saleItems + 1);
    expect(after.stockTransactions).toBe(onlineState.stockTransactions + 1);
    expect(after.batches?.[0][1]).toBe(0.5);
    expect(after.aggregate?.[0][1]).toBe(0.5);
    const evidence = testInfo.outputPath('online-offline-receipt-parity.json');
    await writeFile(evidence, JSON.stringify({
      online: onlineState.saleDocuments?.[0],
      issued,
      synced: posted,
      stockMovements: {
        online: onlineState.stockTransactions - before.stockTransactions,
        offline: after.stockTransactions - onlineState.stockTransactions,
      },
    }, null, 2));
    await testInfo.attach('online-offline-receipt-parity', { contentType: 'application/json', path: evidence });
  });

  await test.step('Receive through the single API and resume a PO lot in the browser', async () => {
    await page.getByRole('dialog', { name: 'Sale Queued' }).getByRole('button', { name: /Done$/ }).click();
    await receiveSingleLotAndPurchaseOrder(page, onboarding.origin, stock.itemId);
    expect((await onboarding.snapshot(shop)).aggregate?.[0][1]).toBe(2.5);
  });

  await test.step('Create a second shop and resume its service-only setup without leaking the first', async () => {
    await page.getByRole('button', { name: 'Open profile menu' }).click();
    await page.getByText('Add Shop', { exact: true }).click();
    const second = await createShop(page, 'Onboarding Services');
    await page.getByRole('link', { name: 'Services', exact: true }).click();
    await page.getByRole('button', { name: 'Add Service', exact: true }).click();
    await page.locator('#add-service-name').fill('Basic repair');
    await page.locator('#add-service-price').fill('50');
    await expect(page.locator('#add-service-hsn, #add-service-tax-included')).toHaveCount(0);
    const service = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/services' && response.request().method() === 'POST');
    await page.getByRole('dialog').getByRole('button', { name: 'Add Service', exact: true }).click();
    expect((await service).ok()).toBeTruthy();
    await openSetup(page);
    await expect(page.getByRole('heading', { name: 'Ready to start billing' })).toBeVisible();
    const stockStep = page.locator('[data-step="stock"]');
    await expect(stockStep).toContainText('Not applicable');
    await expect(stockStep.getByRole('link', { name: 'Receive stock' })).toHaveCount(0);
    await page.getByRole('link', { name: 'Preview sample receipt' }).click();
    await expect(page.getByRole('article')).toContainText('Basic repair');
    await expect(page.getByRole('article')).not.toContainText(product);
    await page.getByRole('button', { name: 'I checked this sample' }).click();
    await expect(page.getByText('Sample checked')).toBeVisible();
    expect((await onboarding.snapshot(second)).sales).toBe(0);
    await page.getByRole('link', { name: 'Back to shop setup' }).click();

    await page.getByRole('button', { name: 'Switch active shop' }).click();
    await page.getByRole('menuitem', { name: /Onboarding Market/ }).click();
    await expect(page).toHaveURL(/\/dashboard$/);
    await openSetup(page);
    await expect(page.locator('[data-step="sample"]')).toContainText('Optional');
    await expect(page.locator('[data-step="stock"]')).toContainText('Complete');
  });
  await test.step('Keep the GST controls and tax invoice for a Regular shop', async () => {
    await page.getByRole('button', { name: 'Open profile menu' }).click();
    await page.getByText('Add Shop', { exact: true }).click();
    await createShop(page, 'Onboarding Regular', 'Regular');
    await receiveAndSellRegularStock(page, onboarding.origin);
  });

});
