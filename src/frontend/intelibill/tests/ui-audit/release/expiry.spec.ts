import { batchPage } from '../fixtures/batch-directory.fixture';
import { observeOnlyShopSetup } from '../support/shop-setup-mock';
import { customerDirectoryResponse } from '../support/party-directory-mock';
import { test, expect, type Locator, type Page, type Route } from '@playwright/test';
import { resolve } from 'node:path';
import { mkdir } from 'node:fs/promises';
import { session, SHOP_A, USER, startPurchaseReceivingServer } from './purchase-receiving-server';
// Built UI checks use routed API fixtures; worker-owned fetches bypass those routes.
test.use({ serviceWorkers: 'block' });
const OUTPUT = resolve(__dirname, '../../../.ui-audit/expiry-task5');
const json = (r: Route, x: unknown, status = 200) =>
  r.fulfill({ status, contentType: 'application/json', body: JSON.stringify(x) });
const today = () =>
  new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date());
const policy = {
  version: 2,
  mode: 'Warn',
  expiryRequired: true,
  sellThroughExpiryDate: true,
  warningDays: 7,
  overrideAllowed: true,
};
const state = {
  defaultPolicy: policy,
  effectivePolicy: policy,
  overridePolicy: null as typeof policy | null,
  catalogVersion: 3,
};
const decision = (allowed = true, approval = false) => ({
  allowed,
  reasonCode: allowed ? (approval ? 'Expiry.Expired' : null) : 'Expiry.RequiredDateMissing',
  warning: approval,
  requiresApproval: approval,
  policyVersion: 2,
  catalogVersion: 3,
  businessDate: today(),
  physicalQuantity: 10,
  quarantinedQuantity: 3,
  availableQuantity: allowed ? 7 : 0,
});
const batch = {
  id: 'batch-held',
  shopId: SHOP_A,
  itemId: 'item-one',
  itemName: 'Milk',
  barcode: 'MILK',
  batchNumber: 'RETURN-LOT',
  quantity: 10,
  originalQuantity: 10,
  quarantinedQuantity: 3,
  availableQuantity: 7,
  costPrice: 40,
  salesPrice: 50,
  mrp: 60,
  taxRatePercent: 0,
  taxIncluded: false,
  purchaseTaxIncluded: false,
  expiryDate: '2026-01-01',
  manufacturingDate: '2025-01-01',
  supplierId: null,
  supplierName: null,
  isVoided: false,
  createdAt: new Date().toISOString(),
  updatedAt: null,
  version: 8,
  quantityScale: 3,
  uom: 'kg',
  sellability: decision(true, true),
};
const history = [
  {
    id: 'root-held',
    inventoryBatchId: batch.id,
    rootChangeId: null,
    action: 'Quarantine',
    quantity: 3,
    sourceKind: 'SaleReturn',
    sourceId: 'sale-return-one',
    sourceLineId: 'line-one',
    expiryDate: '2026-01-01',
    manufacturingDate: '2025-01-01',
    reasonCode: 'Expiry.Expired',
    reason: 'Expiry.Expired',
    businessDate: today(),
    recordedAt: new Date().toISOString(),
    actorUserId: USER,
    policyJson: JSON.stringify(policy),
  },
];
const sellables = [
  {
    kind: 'Goods',
    inventoryBatchId: 'blocked-lot',
    barcode: 'MILK',
    itemName: 'Milk',
    batchNumber: 'NO-DATE',
    quantity: 10,
    availableQuantity: 0,
    quarantinedQuantity: 3,
    salesPrice: 50,
    mrp: 60,
    taxRatePercent: 0,
    taxIncluded: false,
    expiryDate: null,
    version: 8,
    quantityScale: 3,
    uom: 'kg',
    sellability: decision(false),
  },
  {
    kind: 'Goods',
    inventoryBatchId: batch.id,
    barcode: 'MILK',
    itemName: 'Milk',
    batchNumber: 'EXPIRED-WARN',
    quantity: 10,
    availableQuantity: 7,
    quarantinedQuantity: 3,
    salesPrice: 50,
    mrp: 60,
    taxRatePercent: 0,
    taxIncluded: false,
    expiryDate: '2026-01-01',
    version: 8,
    quantityScale: 3,
    uom: 'kg',
    sellability: decision(true, true),
  },
];
const sale = {
  saleId: 'sale-one',
  invoiceNumber: 'A/2627/000123',
  customerId: null,
  customerName: 'Walk-in',
  customerPhone: null,
  paymentMethod: 1,
  soldAt: new Date().toISOString(),
  paidAmount: 100,
  dueAmount: 0,
  totalBeforeDiscount: 100,
  totalDiscountAmount: 0,
  totalAmount: 100,
  totalTaxAmount: 0,
  creditNoteAppliedAmount: 0,
  creditNoteRedemptions: [],
  warnings: [],
  document: null,
  isLegacyDocument: true,
  items: [
    {
      saleItemId: 'sale-item-one',
      lineType: 'Goods',
      itemId: 'item-one',
      serviceId: null,
      itemName: 'Milk',
      lineCode: 'MILK',
      inventoryBatchId: batch.id,
      quantity: 2,
      salesPrice: 50,
      originalSalesPrice: 50,
      finalSalesPrice: 50,
      preTaxAmountBeforeDiscount: 100,
      itemDiscountAmount: 0,
      saleDiscountAmount: 0,
      taxableAmount: 100,
      taxAmount: 0,
      totalAmount: 100,
      savingsAmount: 0,
      taxRatePercent: 0,
      isPriceIncludingTax: false,
      hasPriceMismatch: false,
      returnedQuantity: 1,
      returnableQuantity: 1,
      returnStatus: 'PartiallyReturned',
      hsnCode: '0401',
      uom: 'kg',
      quantityScale: 3,
    },
  ],
  returns: [
    {
      saleReturnId: 'return-one',
      returnNumber: 'SR-1',
      returnedAt: new Date().toISOString(),
      totalRefundAmount: 50,
      dueReductionAmount: 0,
      payoutAmount: 50,
      payoutDestination: 'Refund',
      status: 'Completed',
      isVoided: false,
      voidReason: null,
      notes: null,
      creditNote: null,
      items: [
        {
          saleItemId: 'sale-item-one',
          quantity: 1,
          condition: 1,
          approvedRefundAmount: 50,
          quarantinedQuantity: 1,
          quarantineChangeId: 'root-held',
          dispositionReasonCode: 'Expiry.Expired',
        },
      ],
    },
  ],
};
async function capture(page: Page, options: { path: string; fullPage?: boolean }) {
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
async function fixtures(page: Page) {
  const controls = {
    dispositionMode: 'conflict',
    tradingAuthority: 'observeOnly' as 'observeOnly' | 'expired' | 'active',
    posts: [] as Record<string, unknown>[],
    policyState: structuredClone(state),
    readinessMode: 'ok',
    missingDateLots: 1,
    fullyQuarantined: false,
    released: false,
    disposed: false,
    originallyExpired: false,
    noHolds: false,
  };
  await page.route('**/api/**', async (r) => {
    const path = new URL(r.request().url()).pathname;
    if (path.endsWith('/trading-authority')) {
      if (controls.tradingAuthority !== 'active')
        return json(
          r,
          { code: 'Licence.Expired', enforced: controls.tradingAuthority === 'expired' },
          403,
        );
      return json(r, {
        schemaVersion: 1,
        shopId: SHOP_A,
        enforced: true,
        authorityVerifiedAt: '2026-11-20T00:00:00Z',
        validUntil: '2099-12-31T00:00:00Z',
      });
    }
    if (path === '/api/expiry-policies/readiness') {
      if (controls.readinessMode === 'error')
        return json(r, { code: 'Readiness.Unavailable' }, 503);
      return json(r, {
        businessDate: today(),
        catalogVersion: controls.policyState.catalogVersion,
        results: {
          totalLots: 2,
          missingDateLots: controls.missingDateLots,
          expiredLots: 1,
          quarantinedLots: 1,
          physicalQuantity: 20,
          quarantinedQuantity: 3,
          items: [
            {
              ...batch,
              batchId: batch.id,
              physicalQuantity: 10,
              missingDate: false,
              expired: true,
            },
          ],
        },
      });
    }
    if (path.startsWith('/api/expiry-policies')) {
      if (r.request().method() === 'PUT') {
        const request = r.request().postDataJSON();
        const updated = request.policy ? { ...request.policy, version: 3 } : null;
        const previous = controls.policyState;
        const itemPolicy = path.includes('/items/');
        const defaultPolicy = itemPolicy ? previous.defaultPolicy : updated;
        controls.policyState = {
          catalogVersion: previous.catalogVersion + 1,
          defaultPolicy,
          overridePolicy: itemPolicy ? updated : null,
          effectivePolicy: updated ?? defaultPolicy,
        };
        controls.missingDateLots = 4;
      }
      return json(r, controls.policyState);
    }
    if (path === `/api/shops/${SHOP_A}`)
      return json(r, {
        shopId: SHOP_A,
        setupAccess: observeOnlyShopSetup(SHOP_A),
        name: 'Shop A',
        address: 'Market Road',
        city: 'Bengaluru',
        state: 'Karnataka',
        pincode: '560001',
        contactPerson: 'Owner',
        mobileNumber: '9999999999',
        gstNumber: null,
        bankName: null,
        bankAccountNumber: null,
        bankAccountType: null,
        ifscCode: null,
        accountHolderName: null,
        businessTimeZoneId: 'Asia/Kolkata',
        taxProfile: {
          taxRegime: 'Unregistered',
          legalName: 'Shop A',
          stateCode: '29',
          invoiceSeriesCode: 'A',
          eInvoiceStatus: 'BelowThreshold',
          eInvoiceAttestedAt: null,
        },
      });
    if (path === '/api/inventory/batches/page')
      return json(r, batchPage([
        controls.noHolds
          ? { ...batch, quantity: 0, quarantinedQuantity: 0, availableQuantity: 0 }
          : controls.fullyQuarantined
            ? {
                ...batch,
                expiryDate: '2099-12-31',
                manufacturingDate: null,
                quantity: controls.disposed ? 2 : 3,
                quarantinedQuantity: controls.released || controls.disposed ? 2 : 3,
                availableQuantity: controls.released ? 1 : 0,
                version: controls.released || controls.disposed ? 9 : 8,
                sellability: {
                  ...decision(),
                  allowed: controls.released,
                  requiresApproval: false,
                  reasonCode: controls.released ? null : 'InventoryBatch.InsufficientStock',
                  physicalQuantity: controls.disposed ? 2 : 3,
                  quarantinedQuantity: controls.released || controls.disposed ? 2 : 3,
                  availableQuantity: controls.released ? 1 : 0,
                },
              }
            : batch,
      ]));
    if (path.endsWith('/dispositions')) {
      if (r.request().method() !== 'POST') {
        if (controls.noHolds) return json(r, []);
        const sourceRoot = {
          ...history[0],
          expiryDate: controls.originallyExpired ? '2026-01-01' : null,
          manufacturingDate: null,
          reasonCode: controls.originallyExpired ? 'Expiry.Expired' : 'Expiry.RequiredDateMissing',
          reason: controls.originallyExpired ? 'Expiry.Expired' : 'Expiry.RequiredDateMissing',
        };
        return json(
          r,
          controls.fullyQuarantined
            ? [
                sourceRoot,
                ...(controls.released || controls.disposed
                  ? [
                      {
                        // Consume retains source facts; the corrected current lot date belongs only to the lot.
                        ...sourceRoot,
                        id: controls.disposed ? 'disposed-one' : 'released-one',
                        rootChangeId: sourceRoot.id,
                        action: controls.disposed ? 'Dispose' : 'Release',
                        quantity: 1,
                        reason: String(controls.posts.at(-1)?.['reason'] ?? ''),
                      },
                    ]
                  : []),
              ]
            : history,
        );
      }
      controls.posts.push(r.request().postDataJSON());
      if (controls.dispositionMode === 'release') {
        controls.released = true;
        return json(r, {
          changeId: 'released-one',
          quarantineChangeId: 'root-held',
          batchId: batch.id,
          action: 'Release',
          quantity: 1,
          physicalQuantity: 3,
          quarantinedQuantity: 2,
          rootRemainingQuantity: 2,
          version: 9,
          adjustmentId: null,
        });
      }
      if (controls.dispositionMode === 'dispose') {
        controls.disposed = true;
        return json(r, {
          changeId: 'disposed-one',
          quarantineChangeId: 'root-held',
          batchId: batch.id,
          action: 'Dispose',
          quantity: 1,
          physicalQuantity: 2,
          quarantinedQuantity: 2,
          rootRemainingQuantity: 2,
          version: 9,
          adjustmentId: 'loss-one',
        });
      }
      if (controls.dispositionMode === 'licence-refusal')
        return json(r, { code: 'Licence.Expired', title: 'INTERNAL_DO_NOT_DISPLAY' }, 403);
      return controls.dispositionMode === 'unknown'
        ? r.abort('failed')
        : json(r, { code: 'Inventory.BatchVersionConflict' }, 409);
    }
    if (path.includes('/financial-operations/batch-disposition/'))
      return json(r, { code: 'Operation.NotFound' }, 404);
    if (path === '/api/sales')
      return json(r, {
        items: [
          {
            ...sale,
            itemCount: 1,
            returnNumbers: ['SR-1'],
            status: 'partiallyReturned',
            refundAmount: 50,
            dueReductionAmount: 0,
          },
        ],
        totalCount: 1,
        pageNumber: 1,
        pageSize: 20,
        summary: { periodSales: 100, invoiceCount: 1, refundAmount: 50 },
      });
    if (path === '/api/sales/sale-one') return json(r, sale);
    if (path === '/api/sales/sale-one/returns/preview')
      return json(r, {
        saleId: sale.saleId,
        hasFinancialAccess: true,
        warnings: [],
        financial: {
          totalRefundAmount: 50,
          dueReductionAmount: 0,
          payoutAmount: 50,
          totalTaxableAmount: 50,
          totalTaxAmount: 0,
          customerBalanceBefore: null,
          customerBalanceAfter: null,
        },
        lines: [
          {
            saleItemId: 'sale-item-one',
            itemId: 'item-one',
            inventoryBatchId: batch.id,
            requestedQuantity: 1,
            returnedQuantity: 1,
            returnableQuantity: 1,
            condition: 1,
            willRestock: true,
            physicalRestorationQuantity: 1,
            quarantinedQuantity: 1,
            dispositionReasonCode: 'Expiry.Expired',
            financial: {
              originalCostPrice: 40,
              originalSalesPrice: 50,
              originalTaxRatePercent: 0,
              originalIsPriceIncludingTax: false,
              maxRefundAmount: 50,
              approvedRefundAmount: 50,
              taxableAmount: 50,
              taxAmount: 0,
            },
          },
        ],
      });
    if (path === '/api/sales/sellables') return json(r, sellables);
    if (path === '/api/tills/capabilities')
      return json(r, {
        enabled: false,
        mixedTenderEnabled: false,
        businessDate: today(),
        businessTimeZoneId: 'Asia/Kolkata',
      });
    if (path === '/api/sales/preview') {
      const req = r.request().postDataJSON();
      const total = req.items.reduce(
        (n: number, x: { quantity: number }) => n + x.quantity * 50,
        0,
      );
      return json(r, {
        totalAmount: total,
        totalTaxableAmount: total,
        totalTaxAmount: 0,
        totalDiscountAmount: 0,
        saleLevelEligibleSubtotal: total,
        configuredSaleRule: null,
        infos: [],
        warnings: [],
        lines: req.items.map(
          (x: { inventoryBatchId: string; clientLineKey: string; quantity: number }) => ({
            ...x,
            itemId: 'item-one',
            lineType: 'Goods',
            barcode: 'MILK',
            itemName: 'Milk',
            batchNumber: 'EXPIRED-WARN',
            costPrice: 40,
            salesPrice: 50,
            mrp: 60,
            taxRatePercent: 0,
            isPriceIncludingTax: false,
            preTaxAmountBeforeDiscount: x.quantity * 50,
            itemDiscountAmount: 0,
            saleDiscountAmount: 0,
            taxableAmount: x.quantity * 50,
            taxAmount: 0,
            lineTotalAmount: x.quantity * 50,
            maxAllowedItemDiscountFlat: 10,
            maxAllowedItemDiscountPercent: 20,
            configuredBatchRuleId: null,
            configuredBatchRulePercentage: null,
            hasClientPriceMismatch: false,
          }),
        ),
        expiryDecisions: req.items.map((x: { inventoryBatchId: string; quantity: number }) => ({
          itemId: 'item-one',
          inventoryBatchId: x.inventoryBatchId,
          quantity: x.quantity,
          batchVersion: 8,
          decision: decision(true, true),
        })),
      });
    }
    if (path === '/api/items/details')
      return json(r, {
        name: 'Milk',
        description: '',
        uom: 'kg',
        costPrice: 40,
        mrp: 60,
        salesPrice: 50,
        supplierId: null,
        supplierName: null,
        hsnCode: '0401',
        taxIncluded: false,
        taxRatePercent: 0,
        purchaseTaxIncluded: false,
      });
    if (path === '/api/customers') return json(r, []);
    if (path === '/api/customers/directory')
      return json(r, customerDirectoryResponse([], new URL(r.request().url())));
    return r.fallback();
  });
  return controls;
}
for (const width of [1440, 390]) {
  test(`expiry operator workflows at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    page.setDefaultTimeout(12000);
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    try {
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
      await holdSelect.selectOption(holdValue!);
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
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`fully quarantined corrected-date Release at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.fullyQuarantined = true;
    controls.dispositionMode = 'release';
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const dialog = page.locator('.cdk-overlay-pane.batch-disposition-dialog [role="dialog"]');
      const holdSelect = dialog.getByRole('combobox', {
        name: 'Original quarantine event',
        exact: true,
      });
      const holdValue = await holdSelect
        .locator('option', { hasText: 'Customer return' })
        .getAttribute('value');
      await holdSelect.selectOption(holdValue!);
      const actionSelect = dialog.getByRole('combobox', { name: 'Action', exact: true });
      await expect(
        actionSelect.locator('option', { hasText: 'Release hold' }),
      ).toBeEnabled();
      await actionSelect.selectOption({ label: 'Release hold' });
      await dialog
        .getByLabel('Reason (required, up to 500 characters)')
        .fill('Audited corrected date');
      await capture(page, { path: `${OUTPUT}/${width}-release-fully-quarantined.png` });
      await dialog.getByRole('button', { name: 'Record action', exact: true }).click();
      await expect.poll(() => controls.posts.length).toBe(1);
      expect(controls.posts[0]).toMatchObject({
        action: 'Release',
        quantity: 1,
        expectedVersion: 8,
        quarantineChangeId: 'root-held',
        reason: 'Audited corrected date',
      });
      // The owning inventory page closes a successful action; reopen its freshly loaded history.
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const savedRelease = dialog.locator('li').filter({ hasText: 'Audited corrected date' });
      await expect(savedRelease).toContainText('Release hold · 1');
      await expect(savedRelease).toContainText('Customer return · No expiry date');
      await expect(savedRelease).not.toContainText('2099-12-31');
      await expect(savedRelease).toContainText('Audited corrected date');
      await expect(
        dialog.locator('.stock-summary > div').filter({ hasText: 'Quarantined' }).locator('strong'),
      ).toHaveText('2');
      await dialog
        .locator('li')
        .filter({ hasText: 'Audited corrected date' })
        .scrollIntoViewIfNeeded();
      await capture(page, { path: `${OUTPUT}/${width}-release-saved.png` });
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
      await expiredHoldSelect.selectOption(expiredHoldValue!);
      const expiredActionSelect = dialog.getByRole('combobox', { name: 'Action', exact: true });
      await expect(
        expiredActionSelect.locator('option', { hasText: 'Release hold' }),
      ).toBeDisabled();
      await expect(expiredActionSelect.locator('option:checked')).toHaveText(
        'Dispose as stock loss',
      );
      expect(controls.posts).toHaveLength(1);
      await capture(page, { path: `${OUTPUT}/${width}-release-originally-expired-refused.png` });
    } finally {
      await server.close();
    }
  });
}

async function openDisposition(page: Page): Promise<Locator> {
  await page
    .getByRole('button', { name: 'Quarantine and history', exact: true })
    .filter({ visible: true })
    .first()
    .click();
  return page.locator('.cdk-overlay-pane.batch-disposition-dialog [role="dialog"]');
}

async function selectDispositionHold(dialog: Locator): Promise<Locator> {
  const holdSelect = dialog.getByRole('combobox', {
    name: 'Original quarantine event',
    exact: true,
  });
  const holdValue = await holdSelect
    .locator('option', { hasText: 'Customer return' })
    .getAttribute('value');
  await holdSelect.selectOption(holdValue!);
  return dialog.getByRole('combobox', { name: 'Action', exact: true });
}

const tradingEndedMessage = 'This shop’s trading access has ended.';

async function verifyRestrictedDisposal(
  page: Page,
  width: number,
  posts: Record<string, unknown>[],
) {
  const dialog = await openDisposition(page);
  const actionSelect = await selectDispositionHold(dialog);
  await expect(actionSelect.locator('option', { hasText: 'Release hold' })).toBeDisabled();
  await expect(dialog.getByRole('status')).toContainText(tradingEndedMessage);
  expect(posts).toHaveLength(0);
  await actionSelect.selectOption({ label: 'Dispose as stock loss' });
  await dialog.getByLabel('Reason (required, up to 500 characters)').fill('Discarded held stock');
  const post = dialog.getByRole('button', { name: 'Record action', exact: true });
  await expect(post).toBeEnabled();
  await capture(page, { path: `${OUTPUT}/${width}-licence-disposal-eligible.png` });
  await post.click();
  await expect.poll(() => posts.length).toBe(1);
  expect(posts[0]).toMatchObject({
    action: 'Dispose',
    quantity: 1,
    expectedVersion: 8,
    quarantineChangeId: 'root-held',
    reason: 'Discarded held stock',
  });
  await openDisposition(page);
  await expect(dialog.locator('li').filter({ hasText: 'Discarded held stock' })).toContainText(
    'Dispose as stock loss · 1',
  );
  await expect(dialog.locator('.stock-summary strong')).toHaveText(['2', '2', '0']);
  await capture(page, { path: `${OUTPUT}/${width}-licence-disposal-saved.png` });
}

async function verifyReleaseRefusal(page: Page, width: number, posts: Record<string, unknown>[]) {
  const dialog = await openDisposition(page);
  const actionSelect = await selectDispositionHold(dialog);
  await actionSelect.selectOption({ label: 'Release hold' });
  await dialog.getByLabel('Reason (required, up to 500 characters)').fill('Audited supplier date');
  const post = dialog.getByRole('button', { name: 'Record action', exact: true });
  await post.click();
  await expect(dialog.getByRole('alert')).toContainText(tradingEndedMessage);
  await expect(dialog).not.toContainText('INTERNAL_DO_NOT_DISPLAY');
  await expect(post).toBeDisabled();
  expect(posts.map((row) => row['action'])).toEqual(['Dispose', 'Release']);
  await capture(page, { path: `${OUTPUT}/${width}-licence-release-refused.png` });
}

for (const width of [1440, 390]) {
  test(`restricted quarantine disposition at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.fullyQuarantined = true;
    controls.dispositionMode = 'dispose';
    controls.tradingAuthority = 'expired';
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await verifyRestrictedDisposal(page, width, controls.posts);

      controls.tradingAuthority = 'active';
      controls.dispositionMode = 'licence-refusal';
      await page.reload();
      await verifyReleaseRefusal(page, width, controls.posts);
    } finally {
      await server.close();
    }
  });
}

// Retained old catalogs and expired evidence are future-use refusals, never a rewrite of issued work.
for (const width of [1440, 390]) {
  test(`offline expiry refresh guidance at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    await fixtures(page);
    await page.route('**/api/ping*', (route) => json(route, { code: 'Offline' }, 503));
    const refresh =
      'Refresh the complete expiry catalog online before issuing a new invoice. Existing issued invoices stay recoverable.';
    try {
      await page.goto(`${server.origin}/sales/new`);
      for (const mode of ['legacy', 'invalidated', 'expired', 'valid'] as const) {
        await page.evaluate(
          async ({ shopId, mode }) => {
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
          },
          { shopId: SHOP_A, mode },
        );
        await page.reload();
        await page
          .getByPlaceholder('Search products', { exact: true })
          .fill(mode === 'valid' ? 'ABSENT' : 'MILK');
        await page.getByRole('button', { name: /Search$/ }).click();
        if (mode === 'valid') {
          await expect(
            page.getByText('No available batches found for this barcode.', { exact: true }),
          ).toBeVisible();
          await expect(page.getByText(refresh, { exact: true })).toHaveCount(0);
        } else {
          await expect(page.getByText(refresh, { exact: true })).toBeVisible();
          await expect(
            page.getByText('No available batches found for this barcode.', { exact: true }),
          ).toHaveCount(0);
          if (mode === 'expired') {
            await expect(page.getByRole('button', { name: /OFFLINE-LOT/ })).toHaveAttribute(
              'aria-disabled',
              'true',
            );
            await expect(
              page.locator('.batch-option-price p').filter({ hasText: /^Available$/ }),
            ).toHaveCount(0);
            const layout = await page.locator('.batch-option').evaluate((element) => {
              const id = element.querySelector<HTMLElement>('.batch-option-id')!;
              return {
                overflow: element.scrollWidth - element.clientWidth,
                nameLines:
                  id.getBoundingClientRect().height / parseFloat(getComputedStyle(id).lineHeight),
              };
            });
            expect(
              layout.overflow,
              'refresh, physical and available text must fit the lot card',
            ).toBeLessThanOrEqual(1);
            expect(
              layout.nameLines,
              'lot identity must remain readable beside refresh guidance',
            ).toBeLessThanOrEqual(2);
          }
          await expect(page.getByRole('button', { name: /Add to Cart$/ })).toHaveCount(0);
        }
        await capture(page, { path: `${OUTPUT}/${width}-offline-${mode}.png`, fullPage: true });
      }
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`product expiry settings fit the existing forms at ${width}px`, async ({ page }) => {
    page.setDefaultTimeout(12000);
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    await fixtures(page);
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
    try {
      await page.goto(`${server.origin}/inventory`);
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
      await page
        .getByRole('button', { name: 'Edit', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const editor = page.locator('.cdk-overlay-pane.edit-item-dialog');
      const form = editor.locator('app-expiry-policy-form');
      const productSections = editor.locator('.product-form__section');
      await expect(productSections).toHaveCount(2);
      const sections = await productSections.evaluateAll((elements) =>
        elements.map((element) => {
          const { left, right, top, bottom } = element.getBoundingClientRect();
          return { left, right, top, bottom };
        }),
      );
      if (width > 680) {
        expect(sections[0].top).toBe(sections[1].top);
        expect(sections[1].left).toBeGreaterThan(sections[0].right);
      } else {
        expect(sections[0].left).toBe(sections[1].left);
        expect(sections[1].top).toBeGreaterThan(sections[0].bottom);
      }
      await expect(editor.locator('.stock-display')).toContainText('10 kg');
      await expect(editor.getByRole('button', { name: 'Save product', exact: true })).toBeVisible();
      const disclosure = form.locator('summary');
      await expect(disclosure).toContainText('Using shop policy');
      await expect(form.getByLabel('Use the shop policy', { exact: true })).toBeHidden();
      await disclosure.focus();
      await page.keyboard.press('Enter');
      await form.getByLabel('Use the shop policy', { exact: true }).uncheck();
      await expect(disclosure).toContainText('Using shop policy');
      await form
        .getByRole('combobox', { name: 'Expiry rule', exact: true })
        .selectOption({ label: 'Block expired goods' });
      await form.getByLabel('Near-expiry warning days (0–365)').fill('14');
      await form
        .getByLabel('Reason (required, up to 500 characters)')
        .fill('Item-specific expiry rule');
      expect(await form.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
      await form.scrollIntoViewIfNeeded();
      await capture(page, { path: `${OUTPUT}/${width}-edit-item-policy.png` });
      const request = page.waitForRequest(
        (r) => r.method() === 'PUT' && r.url().endsWith('/expiry-policies/items/item-one'),
      );
      await form.getByRole('button', { name: 'Save expiry policy', exact: true }).click();
      expect((await request).postDataJSON()).toMatchObject({
        expectedCatalogVersion: 3,
        reason: 'Item-specific expiry rule',
        policy: { mode: 'Block', warningDays: 14 },
      });
      await expect(form.getByRole('status')).toContainText('Expiry policy saved');
      await expect(disclosure).toContainText('Product override');
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`empty quarantine explains why no action is available at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.noHolds = true;
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const dialog = page.getByRole('dialog', { name: 'Quarantine and history', exact: true });
      await expect(
        dialog.getByText('No active quarantine holds for this batch.', { exact: false }),
      ).toBeVisible();
      await expect(
        dialog.getByRole('combobox', { name: 'Original quarantine event', exact: true }),
      ).toHaveCount(0);
      await expect(
        dialog.getByRole('textbox', { name: 'Reason (required, up to 500 characters)' }),
      ).toHaveCount(0);
      await expect(dialog.getByRole('button', { name: 'Record action', exact: true })).toHaveCount(
        0,
      );
      await expect(
        dialog.getByRole('button', { name: 'Refresh details', exact: true }),
      ).toBeEnabled();
      await capture(page, { path: `${OUTPUT}/${width}-empty-quarantine.png` });
    } finally {
      await server.close();
    }
  });
}
