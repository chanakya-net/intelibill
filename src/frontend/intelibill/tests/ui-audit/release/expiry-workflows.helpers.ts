import { requiredValue } from '../../helpers/required-value';
import { expect, type Locator, type Page } from '@playwright/test';
import { resolve } from 'node:path';
import { state, json, today, policy } from './expiry-data.fixture';
import type { ExpiryControls } from './expiry-routes.fixture';

export const OUTPUT = resolve(__dirname, '../../../.ui-audit/expiry-task5');
export async function capture(page: Page, options: { path: string; fullPage?: boolean }) {
  // Settle finite UI transitions without hiding content, disabling animations or masking app warnings.
  await page.evaluate(async () => {
    await Promise.all(
      document
        .getAnimations()
        .filter((a) => a.effect?.getTiming().iterations !== Infinity)
        .map((a) => a.finished.catch(() => {})),
    );
  });
  await page.screenshot({ ...options, fullPage: false });
}

export async function checkDispositionRecovery(page: Page, server: { origin: string }, width: number, controls: ExpiryControls) {
  await page.goto(`${server.origin}/inventory/batches`);
  await expect(
    page.getByText('RETURN-LOT', { exact: true }).filter({ visible: true }).first(),
  ).toBeVisible();
  await capture(page, { path: `${OUTPUT}/${width}-lot-statuses.png`, fullPage: true });
  await page
    .getByRole('button', { name: 'Quarantine and history', exact: true })
    .filter({ visible: true })
    .first()
    .click();
  await expect(
    page.getByRole('dialog', { name: 'Quarantine and history', exact: true }),
  ).toBeVisible();
  await expect(page.locator('.cdk-overlay-pane.batch-disposition-dialog li').first()).toContainText(
    'Customer return',
  );
  const holdSelect = page.getByRole('combobox', {
    name: 'Original quarantine event',
    exact: true,
  });
  const holdValue = await holdSelect
    .locator('option', { hasText: 'Customer return' })
    .getAttribute('value');
  await holdSelect.selectOption(requiredValue(holdValue));
  await page
    .getByLabel('Reason (required, up to 500 characters)')
    .fill('Confirmed damaged packaging');
  await page.getByRole('button', { name: 'Record action', exact: true }).click();
  await expect(
    page.getByText('The lot or source changed, or this action was refused.', { exact: false }),
  ).toBeVisible();
  await capture(page, {
    path: `${OUTPUT}/${width}-disposition-conflict-history.png`,
    fullPage: true,
  });
  controls.dispositionMode = 'unknown';
  await page.getByRole('button', { name: 'Record action', exact: true }).click();
  await expect(
    page.getByRole('button', { name: 'Recover the original action', exact: true }),
  ).toBeVisible();
  const originalUnknown = controls.posts[1];
  await page.reload();
  await page
    .getByRole('button', { name: 'Quarantine and history', exact: true })
    .filter({ visible: true })
    .first()
    .click();
  await page.getByRole('button', { name: 'Recover the original action', exact: true }).click();
  await expect.poll(() => controls.posts.length).toBe(3);
  expect(controls.posts[2]).toEqual(originalUnknown);
  await capture(page, {
    path: `${OUTPUT}/${width}-disposition-unknown-recovery.png`,
    fullPage: true,
  });
}

export async function checkSaleWarnings(page: Page, server: { origin: string }, width: number) {
  await page.goto(`${server.origin}/sales/new`);
  await page.getByPlaceholder('Search products', { exact: true }).fill('MILK');
  await page.getByRole('button', { name: /Search$/ }).click();
  await expect(page.getByText('Required expiry date missing', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: /NO-DATE/ })).toHaveAttribute(
    'aria-disabled',
    'true',
  );
  await expect(page.getByRole('button', { name: /Add to Cart$/ })).toHaveCount(0);
  await capture(page, { path: `${OUTPUT}/${width}-blocked-picker.png`, fullPage: true });
  await page.getByText('EXPIRED-WARN', { exact: true }).click();
  await page.getByRole('button', { name: /Add to Cart$/ }).click();
  await expect(
    page.getByRole('heading', { name: 'Expired lots require approval' }),
  ).toBeVisible();
  await page
    .getByLabel('Reason (required, up to 500 characters)')
    .fill('Inspected with customer');
  await capture(page, { path: `${OUTPUT}/${width}-warning-reason.png`, fullPage: true });
}

export async function checkReceiptDates(page: Page, server: { origin: string }, width: number) {
  await page.goto(
    `${server.origin}/inventory/purchase-orders/10000000-0000-4000-8000-000000000001`,
  );
  await page
    .getByRole('button', { name: /Receive$/ })
    .first()
    .click();
  const receipt = page.getByRole('dialog', { name: 'Receive purchase order', exact: true });
  await receipt.locator('app-inventory-barcode-field input').first().fill('MILK');
  for (const [name, value] of Object.entries({
    quantity: '1',
    totalPurchaseCost: '40',
    mrp: '60',
    salesPrice: '50',
  })) {
    const field = receipt.locator(`input[formControlName="${name}"]`).first();
    await field.fill(value);
    await field.press('Tab');
  }
  const [year, month, day] = today().split('-').map(Number);
  for (const [name, date] of [
    ['manufacturingDate', new Date(year, month - 1, day + 1)],
    ['expiryDate', new Date(year, month - 1, day)],
  ] as const) {
    const iso = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
    const field = receipt.locator(`input[type="date"][formControlName="${name}"]`).first();
    await field.fill(iso);
    await field.press('Tab');
    await expect(field).toHaveValue(iso);
  }
  await page
    .getByRole('button', { name: /Receive$/ })
    .last()
    .click();
  await expect(
    page.getByText('Manufacturing date must be on or before expiry date.', { exact: true }),
  ).toBeVisible();
  await page
    .getByText('Manufacturing date must be on or before expiry date.', { exact: true })
    .scrollIntoViewIfNeeded();
  await capture(page, { path: `${OUTPUT}/${width}-receipt-date-error.png`, fullPage: true });
  const expiryField = receipt.locator('input[type="date"][formControlName="expiryDate"]').first();
  await expiryField.fill('');
  await expiryField.press('Tab');
  await page
    .getByRole('button', { name: /Receive$/ })
    .last()
    .click();
  await expect(
    page.getByText('An expiry date is required for this item.', { exact: true }),
  ).toBeVisible();
  await page
    .getByText('An expiry date is required for this item.', { exact: true })
    .scrollIntoViewIfNeeded();
  await capture(page, {
    path: `${OUTPUT}/${width}-receipt-required-error.png`,
    fullPage: true,
  });
}

export async function checkReturnPreview(page: Page, server: { origin: string }, width: number) {
  await page.goto(`${server.origin}/sales`);
  await page
    .getByRole('button', { name: /View receipt/i })
    .first()
    .click();
  await expect(
    page.getByText('Recorded return: 1 units restored to quarantine.', { exact: false }),
  ).toBeVisible();
  await page
    .getByText('Recorded return: 1 units restored to quarantine.', { exact: false })
    .scrollIntoViewIfNeeded();
  await capture(page, { path: `${OUTPUT}/${width}-saved-return.png`, fullPage: true });
  await page.getByRole('button', { name: /Return items$/ }).click();
  await page.locator('.cdk-overlay-pane.return-preview-dialog input[type="checkbox"]').first().check();
  await page
    .locator('.cdk-overlay-pane.return-preview-dialog select.return-preview-select')
    .first()
    .selectOption({ label: 'Restockable' });
  await page.getByRole('button', { name: /Preview refund$/ }).click();
  await expect(
    page.getByText('Restore 1 physical units; 1 units go to quarantine and cannot be sold.', {
      exact: true,
    }),
  ).toBeVisible();
  await page
    .getByText('Restore 1 physical units; 1 units go to quarantine and cannot be sold.', {
      exact: true,
    })
    .scrollIntoViewIfNeeded();
  await capture(page, { path: `${OUTPUT}/${width}-return-preview.png`, fullPage: true });
}

export async function checkPolicyReadiness(page: Page, server: { origin: string }, width: number, controls: ExpiryControls) {
  controls.policyState = {
    ...state,
    defaultPolicy: { ...policy, mode: 'Ignore', expiryRequired: false },
    effectivePolicy: { ...policy, mode: 'Ignore', expiryRequired: false },
  };
  await page.goto(`${server.origin}/inventory/batches`);
  const expand = page.getByRole('button', { name: 'Expand sidebar', exact: true });
  if (await expand.isVisible()) await expand.click();
  if (width < 700) {
    await page.locator('.mobile-menu-trigger').click();
  } else await page.locator('app-sidebar-profile-menu .ib-profile__trigger').click();
  await page
    .getByText('Manage Shop', { exact: true })
    .filter({ visible: true })
    .first()
    .click();
  await page.getByTestId('shop-tab-operations').click();
  await expect(
    page.locator('app-expiry-policy-form').getByRole('heading', { name: 'Expiry policy', exact: true }),
  ).toBeVisible();
  await page.locator('app-expiry-policy-form').scrollIntoViewIfNeeded();
  await expect(page.locator('app-expiry-policy-form')).toContainText('Missing expiry dates: 1');
  await expect(
    page.locator('app-expiry-policy-form select').first().locator('option:checked'),
  ).toContainText('Ignore expiry');
  await expect(
    page.locator('app-expiry-policy-form input[type=checkbox]').first(),
  ).not.toBeChecked();
  await capture(page, { path: `${OUTPUT}/${width}-policy-readiness.png`, fullPage: true });
  await page.locator('app-expiry-policy-form summary').click();
  await expect(page.getByText('Missing expiry dates: 1', { exact: false })).toBeVisible();
  controls.readinessMode = 'error';
  const form = page.locator('app-expiry-policy-form');
  await form.getByLabel('Reason (required, up to 500 characters)').fill('Require dated stock');
  await form.getByRole('button', { name: 'Save expiry policy', exact: true }).click();
  await expect(form).toContainText('Policy 3 · catalog 4');
  await expect(form.getByRole('alert')).toContainText(
    'Readiness could not be loaded for this policy version.',
  );
  await expect(form).not.toContainText('Missing expiry dates: 1');
  await form.getByRole('alert').scrollIntoViewIfNeeded();
  await capture(page, { path: `${OUTPUT}/${width}-policy-readiness-error.png` });
  controls.readinessMode = 'ok';
  await form.getByRole('button', { name: 'Retry readiness', exact: true }).click();
  await expect(form).toContainText('Missing expiry dates: 4');
  await expect(form.getByRole('alert')).toHaveCount(0);
  await form.scrollIntoViewIfNeeded();
  await capture(page, { path: `${OUTPUT}/${width}-policy-readiness-refreshed.png` });
}

export async function checkExpiredRelease(page: Page, width: number, dialog: Locator, controls: ExpiryControls) {
  controls.released = false;
  controls.originallyExpired = true;
  await page.reload();
  await page
    .getByRole('button', { name: 'Quarantine and history', exact: true })
    .filter({ visible: true })
    .first()
    .click();
  const expiredHoldSelect = dialog.getByRole('combobox', {
    name: 'Original quarantine event',
    exact: true,
  });
  const expiredHoldValue = await expiredHoldSelect
    .locator('option', { hasText: 'Customer return' })
    .getAttribute('value');
  await expiredHoldSelect.selectOption(requiredValue(expiredHoldValue));
  const expiredActionSelect = dialog.getByRole('combobox', { name: 'Action', exact: true });
  await expect(
    expiredActionSelect.locator('option', { hasText: 'Release hold' }),
  ).toBeDisabled();
  await expect(expiredActionSelect.locator('option:checked')).toHaveText(
    'Dispose as stock loss',
  );
  expect(controls.posts).toHaveLength(1);
  await capture(page, { path: `${OUTPUT}/${width}-release-originally-expired-refused.png` });
}

export async function installItemRoute(page: Page) {
  const item = {
    id: 'item-one',
    name: 'Milk',
    barcode: 'MILK',
    description: null,
    uom: 'kg',
    unitCode: 'KGM',
    quantityScale: 3,
    isActive: true,
    currentStock: 10,
    unitPrice: 50,
    stockValueAtSalesPrice: 400,
    reorderLevel: 2,
    stockStatus: 'inStock',
    hsnCode: '0401',
    defaultTaxRatePercent: 0,
    defaultTaxIncluded: false,
  };
  await page.route('**/api/items?*', (r) =>
    json(r, {
      items: [item],
      totalCount: 1,
      pageNumber: 1,
      pageSize: 20,
      summary: {
        totalItems: 1,
        activeItems: 1,
        inactiveItems: 0,
        runningLowStockCount: 0,
        criticalStockCount: 0,
        totalStockValueAtSalesPrice: 400,
      },
    }),
  );
}

export async function checkNewProduct(page: Page, width: number) {
  await page.getByRole('button', { name: 'Add New Product', exact: true }).click();
  const add = page.locator('.cdk-overlay-pane.add-product-dialog [role="dialog"]');
  await expect(add.locator('app-expiry-policy-form')).toHaveCount(0);
  const hint = add
    .locator('.product-form')
    .getByText('New items inherit the shop expiry policy.', { exact: false });
  await hint.scrollIntoViewIfNeeded();
  await expect(hint).toBeVisible();
  await expect(
    add.getByRole('button', { name: 'Save expiry policy', exact: true }),
  ).toHaveCount(0);
  expect(await hint.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
  await capture(page, { path: `${OUTPUT}/${width}-add-product-inheritance.png` });
  await add.getByRole('button', { name: 'Cancel', exact: true }).click();
}

interface SnapshotOptions {
  shopId: string;
  mode: 'legacy' | 'invalidated' | 'expired' | 'valid';
}

// eslint-disable-next-line max-lines-per-function -- Playwright serializes this self-contained IndexedDB transaction into the page.
export async function seedExpirySnapshot({ shopId, mode }: SnapshotOptions) {
  const deviceId = 'expiry-test-device';
  const snapshotId = 'expiry-test-snapshot';
  const now = Date.now();
  localStorage.setItem(`intelibill.offlineSales.deviceId.v1:${shopId}`, deviceId);
  localStorage.setItem(
    `intelibill.offlineSales.deviceSettings.v1:${shopId}:${deviceId}`,
    JSON.stringify({
      shopId,
      deviceId,
      enabled: true,
      label: 'Test counter',
      lastCompleteSnapshotAt: new Date(now).toISOString(),
    }),
  );
  const db = await new Promise<IDBDatabase>((resolve, reject) => {
    const r = indexedDB.open('intelibill-offline-sales-snapshot', 2);
    r.onupgradeneeded = () => {
      for (const [name, keyPath] of [
        ['snapshot-attempts', 'snapshotId'],
        ['shop-pointers', 'shopId'],
        ['batches', 'key'],
        ['customers', 'key'],
        ['discount-rules', 'key'],
        ['active-leases', 'key'],
        ['services', 'key'],
      ])
        if (!r.result.objectStoreNames.contains(name))
          r.result.createObjectStore(name, { keyPath });
    };
    r.onsuccess = () => resolve(r.result);
    r.onerror = () => reject(r.error);
  });
  await new Promise<void>((resolve, reject) => {
    const tx = db.transaction(
      ['snapshot-attempts', 'shop-pointers', 'batches'],
      'readwrite',
    );
    tx.objectStore('snapshot-attempts').put({
      snapshotId,
      shopId,
      schemaVersion: mode === 'legacy' ? 3 : 4,
      businessTimeZoneId: 'Asia/Kolkata',
      catalogVersion: 3,
      status: 'complete',
      startedAt: new Date(now - 1000).toISOString(),
      completedAt: new Date(now).toISOString(),
    });
    tx.objectStore('shop-pointers').put({
      shopId,
      usableSnapshotId: snapshotId,
      usableCompletedAt: new Date(now).toISOString(),
      stale: mode === 'invalidated',
    });
    tx.objectStore('batches').put({
      key: `${snapshotId}::offline-milk`,
      snapshotId,
      shopId,
      entityId: 'offline-milk',
      writtenAt: new Date(now).toISOString(),
      entity: {
        batchId: 'offline-milk',
        itemId: 'milk',
        itemName: 'Milk',
        barcode: 'MILK',
        uom: 'kg',
        batchNumber: 'OFFLINE-LOT',
        quantity: 10,
        costPrice: 40,
        mrp: 60,
        salesPrice: 50,
        taxRatePercent: 0,
        taxIncluded: false,
        purchaseTaxIncluded: false,
        expiryDate: null,
        manufacturingDate: null,
        expiryEvidenceId: 'retained-proof',
        effectivePolicy: {
          version: 2,
          mode: 'Ignore',
          expiryRequired: false,
          sellThroughExpiryDate: true,
          warningDays: 7,
          overrideAllowed: false,
        },
        physicalQuantity: 10,
        quarantinedQuantity: 0,
        availableQuantity: 10,
        batchVersion: 8,
        expiryCapturedAt: new Date(now - 172800000).toISOString(),
        expiryEvidenceExpiresAt: new Date(
          now + (mode === 'expired' ? -86400000 : 86400000),
        ).toISOString(),
      },
    });
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
  db.close();
}
