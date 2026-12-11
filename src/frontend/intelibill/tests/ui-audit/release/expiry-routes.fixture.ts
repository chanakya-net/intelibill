import { batchPage } from '../fixtures/batch-directory.fixture';
import { observeOnlyShopSetup } from '../support/shop-setup-mock';
import { customerDirectoryResponse } from '../support/party-directory-mock';
import { type Page, type Route } from '@playwright/test';
import { SHOP_A } from './purchase-receiving-server';
import { state, json, today, batch, decision, history, sale, sellables } from './expiry-data.fixture';

function expiryControls() {
  return {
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
}

export type ExpiryControls = ReturnType<typeof expiryControls>;

export async function fixtures(page: Page) {
  const controls = expiryControls();
  await page.route('**/api/**', async (r) => {
    const path = new URL(r.request().url()).pathname;
    return servePolicies(r, path, controls)
      ?? serveShop(r, path)
      ?? serveBatches(r, path, controls)
      ?? serveDispositions(r, path, controls)
      ?? serveReturns(r, path)
      ?? serveSales(r, path)
      ?? serveDirectory(r, path)
      ?? r.fallback();
  });
  return controls;
}

function servePolicies(r: Route, path: string, controls: ExpiryControls): Promise<void> | undefined {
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
  return undefined;
}

function serveShop(r: Route, path: string): Promise<void> | undefined {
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
  return undefined;
}

function serveBatches(r: Route, path: string, controls: ExpiryControls): Promise<void> | undefined {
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
  return undefined;
}

function serveDispositions(r: Route, path: string, controls: ExpiryControls): Promise<void> | undefined {
  if (path.endsWith('/dispositions')) {
    if (r.request().method() !== 'POST') {
      return dispositionHistory(r, controls);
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
  return undefined;
}

function serveReturns(r: Route, path: string): Promise<void> | undefined {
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
  return undefined;
}

function serveSales(r: Route, path: string): Promise<void> | undefined {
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
  return undefined;
}

function serveDirectory(r: Route, path: string): Promise<void> | undefined {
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
  return undefined;
}


function dispositionHistory(r: Route, controls: ExpiryControls) {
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
