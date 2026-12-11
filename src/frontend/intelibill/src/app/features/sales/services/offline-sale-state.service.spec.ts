/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { ShopContextService } from '../../../core/context/shop-context.service';
import 'fake-indexeddb/auto';
import { OfflineIssuanceLock } from '../../../core/storage/offline-issuance-lock';
import { OfflineIssuanceAuthorityService, type OfflineIssuanceGrant } from './offline-issuance-authority.service';
import { signal } from '@angular/core';
import { NewSalePageOfflineFlowService } from '../pages/new-sale-page.offline-flow.service';
import { expiryStatusKey } from '../../expiry/services/expiry-policy-evaluator';
import { BatchPickerDialogComponent } from '../components/new-sale/batch-picker-dialog.component';
import { OfflineSalesQueueIndexedDbService } from './offline-sales-queue-indexeddb.service';
import { calculateOfflineFrozenSale } from './offline-sale-pricing-calculator';
import { evaluateOfflineSaleEconomics } from './offline-sale-economics';
import { buildOfflineInvoiceDocument } from './offline-invoice-document.builder';
import { SaleCartStateService } from './sale-cart-state.service';
import { batchToGoodsSellable, goodsSellableToBatch } from '../utils/sellable-goods.mapper';
import type { SellableGoodsDto } from './sale.models';
import type { AvailableBatchDto } from '../../inventory/services/inventory.models';
import { disabledTillProviders } from '../../../../tests/tills/disabled-till.providers';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import type { AuthSession } from '../../../core/auth/auth.models';
import { InvoiceLeaseIndexedDbService } from '../../../core/storage/invoice-lease-indexeddb.service';
import { AuthService } from '../../../core/auth/auth.service';
import { OfflineSalesDeviceSettingsStorage } from '../../../core/storage/offline-sales-device-settings.storage';
import { OfflineSalesSnapshotIndexedDbService } from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { OfflineSaleFinalizationService } from './offline-sale-finalization.service';
import { OfflineSalesQueueSyncService } from './offline-sales-queue-sync.service';
import type { OfflineSaleSubmitResult } from './offline-sale-state.service';
import {
  OfflineSaleStateService,
} from './offline-sale-state.service';
import { requiredValue } from '../../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('OfflineSaleStateService', () => {
  const activeSession = {
    activeShopId: 'shop-1',
  } as unknown as AuthSession;

  const settingsStorage = {
    loadSettings: vi.fn<OfflineSalesDeviceSettingsStorage['loadSettings']>(),
    updateSettings: vi.fn<OfflineSalesDeviceSettingsStorage['updateSettings']>(),
  };

  const snapshotDb = {
    getUsableBatches: vi.fn<OfflineSalesSnapshotIndexedDbService['getUsableBatches']>(),
    getUsableServices: vi.fn<OfflineSalesSnapshotIndexedDbService['getUsableServices']>(),
    getUsableDiscountRules: vi.fn<OfflineSalesSnapshotIndexedDbService['getUsableDiscountRules']>(),
    getUsableCustomers: vi.fn<OfflineSalesSnapshotIndexedDbService['getUsableCustomers']>(),
    getUsableSnapshotInfo: vi.fn<OfflineSalesSnapshotIndexedDbService['getUsableSnapshotInfo']>(),
  };

  const queueSync = {
    refreshActiveStatusCounts: vi.fn<OfflineSalesQueueSyncService['refreshActiveStatusCounts']>(),
  };

  const finalization = {
    finalizeAndQueue: vi.fn<OfflineSaleFinalizationService['finalizeAndQueue']>(),
  };

  const authService = {
    session: vi.fn<AuthService['session']>(),
    canUseOfflineSalesAuthGrace: vi.fn<AuthService['canUseOfflineSalesAuthGrace']>(),
  };

  function makeBaseSettings() {
    return {
      shopId: 'shop-1',
      deviceId: 'device-1',
      label: 'Counter 1',
      enabled: true,
      enabledAt: '2026-05-22T00:00:00.000Z',
      enabledByUserId: 'user-1',
      enabledByUserName: 'Owner',
      lastCompleteSnapshotAt: '2026-05-22T00:00:00.000Z',
      lastApiVerifiedAt: '2026-05-22T00:00:00.000Z',
      lastSnapshotWarningMarker: null,
      lastReservedLease: {
        leaseId: 'lease-1',
        fiscalYear: '2026-27',
        remainingCount: 5,
        expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
      },
    };
  }

  function buildSubmitPayload(customerId: string | null) {
    return {
      clientSaleId: crypto.randomUUID(),
      paymentMethod: 1,
      paidAmount: 100,
      dueAmount: 0,
      totalAmount: 100,
      customerId,
      customerName: 'Alice',
      customerPhone: '9999999999',
      selectedCustomerId: customerId,
      saleDiscountType: 0 as const,
      saleDiscountValue: 0,
      lines: [
        {
          clientLineId: 'line-1',
          inventoryBatchId: 'batch-1',
          itemId: 'item-1',
          barcode: '111',
          itemName: 'Item 1',
          batchNumber: 'B1',
          quantity: 1,
          salesPrice: 100,
          mrp: 100,
          costPrice: 80,
          taxRatePercent: 0,
          taxIncluded: false,
          itemDiscount: { type: 0 as const, value: 0 },
          hsnCode: null,
        },
      ],
    };
  }

  const previewPermission = {
    ok: true,
    lease: { nextNumber: 1, rangeEnd: 5, sellerProfile: { seller: { taxRegime: 'Regular' } } },
  } as OfflineIssuanceGrant;
  const authority = {
    capture: vi.fn(),
    authorize: vi.fn<OfflineIssuanceAuthorityService['authorize']>(),
    refusalNow: vi.fn<OfflineIssuanceAuthorityService['refusalNow']>(),
  };

  const leaseDb = { loadLease: vi.fn<InvoiceLeaseIndexedDbService['loadLease']>() };

  function setup() {
    TestBed.configureTestingModule({
      providers: [
        ...disabledTillProviders(),
        OfflineSaleStateService,
        { provide: OfflineIssuanceAuthorityService, useValue: authority },
        {
          provide: OfflineIssuanceLock,
          useValue: { runExclusive: async (_shop: string, work: () => Promise<unknown>) => ({ acquired: true, value: await work() }) },
        },
        { provide: AuthService, useValue: authService },
        { provide: OfflineSalesDeviceSettingsStorage, useValue: settingsStorage },
        { provide: OfflineSalesSnapshotIndexedDbService, useValue: snapshotDb },
        { provide: OfflineSalesQueueSyncService, useValue: queueSync },
        { provide: OfflineSaleFinalizationService, useValue: finalization },
        { provide: InvoiceLeaseIndexedDbService, useValue: leaseDb },
      ],
    });

    return TestBed.inject(OfflineSaleStateService);
  }

  beforeEach(() => {
    TestBed.resetTestingModule();
    authService.session.mockReturnValue(activeSession);
    authService.canUseOfflineSalesAuthGrace.mockResolvedValue(true);
    settingsStorage.loadSettings.mockReturnValue(makeBaseSettings());
    settingsStorage.updateSettings.mockImplementation((shopId, update) => {
      const current = makeBaseSettings();
      if (current.shopId !== shopId) {
        return null;
      }
      return update(current);
    });
    snapshotDb.getUsableBatches.mockResolvedValue([{ batchId: 'batch-1', itemId: 'item-1', itemName: 'Milk',
      barcode: 'x', batchNumber: 'B', quantity: 10,
      uom: 'kg', costPrice: 40, mrp: 60, salesPrice: 50, taxRatePercent: 0, taxIncluded: false, purchaseTaxIncluded: false,
      expiryDate: null, manufacturingDate: null, expiryEvidenceId: 'proof', effectivePolicy: {
        version: 2,
        mode: 'Ignore',
        expiryRequired: false,
        sellThroughExpiryDate: true,
        warningDays: 7,
        overrideAllowed: false
      },
      physicalQuantity: 10, quarantinedQuantity: 0, availableQuantity: 10, batchVersion: 8, expiryCapturedAt: new Date(
        Date.now() - 1000
      ).toISOString(), expiryEvidenceExpiresAt: new Date(
        Date.now() + 86400000
      ).toISOString() }]);
    snapshotDb.getUsableSnapshotInfo.mockResolvedValue({
      snapshotId: 'snapshot-1', schemaVersion: 4, businessTimeZoneId: 'Asia/Kolkata', catalogVersion: 3,
      completedAt: new Date().toISOString(),
    });
    queueSync.refreshActiveStatusCounts.mockResolvedValue({
      pending: 1,
      syncing: 0,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 1,
    });
    vi.clearAllMocks();
    authority.capture.mockReturnValue({ shopId: 'shop-1' });
    authority.authorize.mockResolvedValue(previewPermission);
    authority.refusalNow.mockReturnValue(null);
    snapshotDb.getUsableServices.mockResolvedValue([]);
    snapshotDb.getUsableDiscountRules.mockResolvedValue([]);
    leaseDb.loadLease.mockResolvedValue({ sellerProfile: { seriesCode: 'A' } } as never);
  });

  function pageSearch(service: OfflineSaleStateService) {
    const page = {
      offlineSaleState: service,
      isSearchingBatches: signal(false),
      batchSearchError: signal(''),
      availableBatches: signal<readonly AvailableBatchDto[]>([]),
      availableSellables: signal([]),
      showBatchPicker: signal(false),
    };
    const search = (term: string) =>
      NewSalePageOfflineFlowService.prototype.searchOfflineCatalog.call(
        page as unknown as NewSalePageOfflineFlowService,
        term,
      );
    return { page, search };
  }

  for (const schemaVersion of [1, 2, 3]) {
    it(`explains refresh at the page consumer for a legacy schema${schemaVersion} catalog`, async () => {
      snapshotDb.getUsableSnapshotInfo.mockResolvedValue({
        snapshotId: 'legacy',
        schemaVersion,
        completedAt: new Date().toISOString(),
      });
      const { page, search } = pageSearch(setup());
      await search('milk');
      expect(page.batchSearchError()).toBe('expiry.offline.refresh');
      expect(page.availableBatches()).toEqual([]);
      expect(page.showBatchPicker()).toBe(false);
      expect(page.isSearchingBatches()).toBe(false);
    });
  }

  it('explains refresh for an invalidated future catalog and retains the complete issued invoice', async () => {
    const db = new OfflineSalesSnapshotIndexedDbService();
    const queue = new OfflineSalesQueueIndexedDbService();
    const id = crypto.randomUUID();
    const batch = (await snapshotDb.getUsableBatches('shop-1'))[0];
    await db.beginAttempt({
      snapshotId: id,
      shopId: 'shop-1',
      schemaVersion: 4,
      businessTimeZoneId: 'Asia/Kolkata',
      catalogVersion: 3,
      startedAt: new Date().toISOString(),
    });
    await db.writeBatch(id, 'shop-1', batch);
    await db.markComplete(id, 'shop-1', new Date().toISOString());
    const soldAt = '2026-11-08T12:00:00Z';
    const pricing = calculateOfflineFrozenSale({
      ...buildSubmitPayload(null),
      soldAt,
      saleDiscount: { type: 0, value: 0 },
      rules: [],
    });
    const document = buildOfflineInvoiceDocument({
      sellerProfile: {
        seller: {
          legalName: 'Original shop',
          tradeName: 'Original shop',
          address: 'Original address',
          stateCode: '29',
          stateName: 'Karnataka',
          gstin: null,
          taxRegime: 'Unregistered',
        },
        eInvoiceStatus: 'BelowThreshold',
        seriesCode: 'A',
      },
      fiscalYearStart: 2026,
      soldAt,
      pricing,
      customer: null,
      customerName: null,
      customerPhone: null,
    });
    if (!document.ok)
      throw new Error('Invalid issued invoice fixture');
    const payload = {
      clientSaleId: id,
      idempotencyKey: id,
      shopId: 'shop-1',
      deviceId: 'device-1',
      invoiceNumber: 'A/2627/000001',
      soldAt,
      pricing,
      document: { ...document.draft, number: 'A/2627/000001' },
      paymentMethod: 1,
      customerId: null,
      customerName: null,
      customerPhone: null,
      issuedByUserId: 'user-1',
    };
    await queue.savePendingSale({ ...payload, payload });
    const before = await queue.getQueuedSale('shop-1', 'device-1', id);
    await db.invalidateForShop('shop-1');
    snapshotDb.getUsableSnapshotInfo.mockImplementation((shopId) =>
      db.getUsableSnapshotInfo(shopId),
    );
    const { page, search } = pageSearch(setup());
    await search('milk');
    expect(page.batchSearchError()).toBe('expiry.offline.refresh');
    expect(page.availableBatches()).toEqual([]);
    expect(page.showBatchPicker()).toBe(false);
    expect(await queue.getQueuedSale('shop-1', 'device-1', id)).toEqual(before);
    expect((await queue.getQueuedSale('shop-1', 'device-1', id))?.payload).toEqual(payload);
  });

  it('shows no matches only for a genuinely empty valid catalog search', async () => {
    snapshotDb.getUsableServices.mockResolvedValue([]);
    const { page, search } = pageSearch(setup());
    await search('no such product');
    expect(page.batchSearchError()).toBe('sales.newSale.noBatchesFound');
    expect(page.showBatchPicker()).toBe(false);
  });

  it('shows refresh rather than Available for otherwise eligible lots after evidence expiry', async () => {
    const [batch] = await snapshotDb.getUsableBatches('shop-1');
    snapshotDb.getUsableBatches.mockResolvedValue([
      {
        ...batch,
        expiryCapturedAt: new Date(Date.now() - 172800000).toISOString(),
        expiryEvidenceExpiresAt: new Date(Date.now() - 1000).toISOString(),
      },
    ]);
    snapshotDb.getUsableServices.mockResolvedValue([]);
    const { page, search } = pageSearch(setup());
    await search('milk');
    expect(page.batchSearchError()).toBe('');
    expect(page.showBatchPicker()).toBe(true);
    const [lot] = page.availableBatches();
    expect(lot.sellability).toMatchObject({ allowed: false, availableQuantity: 0 });
    expect(lot.availableQuantity).toBe(0);
    expect(expiryStatusKey(lot.sellability)).toBe('expiry.offline.refresh');
    const picker = TestBed.runInInjectionContext(() => new BatchPickerDialogComponent());
    picker.onSelectBatch({ ...lot, kind: 'Goods' } as SellableGoodsDto);
    expect(picker.selectedBatch).toBeNull();
    expect(picker.canAdd({ ...lot, kind: 'Goods' } as SellableGoodsDto)).toBe(false);
  });

  it('keeps refresh guidance on an expired-evidence retained cart preview', async () => {
    const [batch] = await snapshotDb.getUsableBatches('shop-1');
    snapshotDb.getUsableBatches.mockResolvedValue([
      {
        ...batch,
        expiryCapturedAt: new Date(Date.now() - 172800000).toISOString(),
        expiryEvidenceExpiresAt: new Date(Date.now() - 1000).toISOString(),
      },
    ]);
    snapshotDb.getUsableDiscountRules.mockResolvedValue([]);
    const preview = await setup().buildOfflinePreview(
      [
        {
          clientLineKey: 'line-1',
          inventoryBatchId: 'batch-1',
          barcode: 'x',
          itemName: 'Milk',
          batchNumber: 'B',
          quantity: 1,
          availableQuantity: 10,
          salesPrice: 50,
          mrp: 60,
          costPrice: 40,
          taxRatePercent: 0,
          taxIncluded: false,
          itemDiscountType: 0,
          itemDiscountValue: 0,
          hsnCode: null,
          uom: 'kg',
          quantityScale: 3,
          documentUnit: 'KGS',
        },
      ],
      {
        paymentMethod: 1,
        paidAmount: 50,
        customerId: null,
        customerName: null,
        customerPhone: null,
        saleDiscountType: 0,
        saleDiscountValue: 0,
      },
    );
    const decision = requiredValue(preview.expiryDecisions)[0].decision;
    expect(decision).toMatchObject({ allowed: false, availableQuantity: 0 });
    expect(expiryStatusKey(decision)).toBe('expiry.offline.refresh');
  });

  it('reevaluates a retained cart on the current shop day and refuses offline warning approval', async () => {
    snapshotDb.getUsableDiscountRules.mockResolvedValue([]);
    snapshotDb.getUsableBatches.mockResolvedValue([{ batchId: 'batch-1', itemId: 'item-1', barcode: 'x',
      itemName: 'Milk', batchNumber: 'B', quantity: 10,
      uom: 'kg', costPrice: 40, salesPrice: 50, mrp: 60, taxRatePercent: 0, taxIncluded: false, purchaseTaxIncluded: false,
      manufacturingDate: null, expiryDate: '2020-01-01', expiryEvidenceId: 'proof', effectivePolicy: {
        version: 2,
        mode: 'Warn',
        expiryRequired: true,
        sellThroughExpiryDate: true,
        warningDays: 7,
        overrideAllowed: true
      },
      physicalQuantity: 10, quarantinedQuantity: 3, availableQuantity: 7, batchVersion: 8, expiryCapturedAt: new Date(
        Date.now() - 1000
      ).toISOString(), expiryEvidenceExpiresAt: new Date(
        Date.now() + 86400000
      ).toISOString() }]);
    const service = setup();
    const preview = await service.buildOfflinePreview([{ clientLineKey: 'line-1', inventoryBatchId: 'batch-1',
      barcode: 'x', itemName: 'Milk', batchNumber: 'B', quantity: 1,
      availableQuantity: 10, salesPrice: 50, mrp: 60, costPrice: 40, taxRatePercent: 0, taxIncluded: false,
        itemDiscountType: 0, itemDiscountValue: 0, hsnCode: null, uom: 'kg', quantityScale: 3,
        documentUnit: 'KGS' }],
      {
        paymentMethod: 1,
        paidAmount: 50,
        customerId: null,
        customerName: null,
        customerPhone: null,
        saleDiscountType: 0,
        saleDiscountValue: 0
      });
    expect(preview.expiryDecisions?.[0].decision).toMatchObject({ allowed: false, availableQuantity: 0, requiresApproval: true });
  });

  it('offers midpoint-safe item ceilings consistent with issuance', async () => {
    const [batch] = await snapshotDb.getUsableBatches('shop-1');
    snapshotDb.getUsableBatches.mockResolvedValue([{ ...batch, salesPrice: 4, mrp: 4, costPrice: 2.01 }]);
    snapshotDb.getUsableDiscountRules.mockResolvedValue([]);
    const service = setup();
    const preview = await service.buildOfflinePreview(
      [
        {
          clientLineKey: 'mid',
          inventoryBatchId: 'batch-1',
          barcode: 'x',
          itemName: 'Midpoint',
          batchNumber: 'B',
          quantity: 0.5,
          availableQuantity: 10,
          salesPrice: 4,
          mrp: 4,
          costPrice: 2.01,
          taxRatePercent: 0,
          taxIncluded: false,
          itemDiscountType: 0,
          itemDiscountValue: 0,
          hsnCode: null,
          uom: 'KG',
          quantityScale: 3,
          documentUnit: 'KGS',
        },
      ],
      {
        paymentMethod: 1,
        paidAmount: 2,
        customerId: null,
        customerName: null,
        customerPhone: null,
        saleDiscountType: 0,
        saleDiscountValue: 0,
      },
    );
    expect(preview.lines[0].economics?.economicCost).toBe(1.01);
    expect(preview.lines[0].maxAllowedItemDiscountFlat).toBe(0.99);
    expect(preview.lines[0].maxAllowedItemDiscountPercent).toBe(49.5);
  });

  it('builds the offline preview from the captured price and discounts', async () => {
    const [batch] = await snapshotDb.getUsableBatches('shop-1');
    snapshotDb.getUsableBatches.mockResolvedValue([{ ...batch, salesPrice: 100, mrp: 110, costPrice: 80 }]);
    snapshotDb.getUsableDiscountRules.mockResolvedValue([
      {
        ruleId: 'rule-1',
        ruleType: 'BatchPercentage',
        name: 'Batch Rule',
        percentage: 10,
        inventoryBatchId: 'batch-1',
        belowCostConfirmed: false,
      },
    ]);

    const service = setup();
    const preview = await service.buildOfflinePreview(
      [
        {
          clientLineKey: 'line-1',
          inventoryBatchId: 'batch-1',
          barcode: '111',
          itemName: 'Item 1',
          batchNumber: 'B1',
          quantity: 1,
          availableQuantity: 10,
          salesPrice: 100,
          mrp: 110,
          costPrice: 80,
          taxRatePercent: 0,
          taxIncluded: false,
          itemDiscountType: 0,
          itemDiscountValue: 0,
          hsnCode: null,
          uom: 'PCS',
          quantityScale: 0,
          documentUnit: 'NOS',
        },
      ],
      {
        paymentMethod: 1,
        paidAmount: 100,
        customerId: null,
        customerName: null,
        customerPhone: null,
        saleDiscountType: 0,
        saleDiscountValue: 0,
      },
    );

    expect(preview.totalAmount).toBe(90);
    expect(preview.configuredSaleRule).toBeNull();
    expect(preview.lines).toHaveLength(1);
    expect(preview.lines[0].configuredBatchRuleId).toBe('rule-1');
    expect(preview.lines[0].hasClientPriceMismatch).toBe(false);
  });

  it('sells a schema4 batch without optional unit precision as whole units printed NOS', async () => {
    const batchRow = {
      expiryDate: null, manufacturingDate: null, expiryEvidenceId: 'proof-1', effectivePolicy: {
        version: 2,
        mode: 'Ignore' as const,
        expiryRequired: false,
        sellThroughExpiryDate: true,
        warningDays: 7,
        overrideAllowed: false
      },
      physicalQuantity: 10, quarantinedQuantity: 0, availableQuantity: 10, batchVersion: 8,
      expiryCapturedAt: new Date(Date.now() - 1000).toISOString(), expiryEvidenceExpiresAt: new Date(Date.now() + 86400000).toISOString(),
      batchId: 'batch-old',
      itemId: 'item-1',
      itemName: 'Rice',
      barcode: 'RICE',
      uom: 'kg',
      batchNumber: 'B1',
      quantity: 10,
      costPrice: 40,
      mrp: 60,
      salesPrice: 50,
      taxRatePercent: 5,
      taxIncluded: false,
      purchaseTaxIncluded: false,
    };
    snapshotDb.getUsableBatches.mockResolvedValue([
      batchRow,
      {
        ...batchRow,
        batchId: 'batch-new',
        batchNumber: 'B2',
        quantityScale: 3,
        documentUnit: 'KGS',
      },
    ]);
    snapshotDb.getUsableServices.mockResolvedValue([]);

    const service = setup();
    const results = await service.searchOfflineCatalog('rice');

    expect(results.find((row) => row.inventoryBatchId === 'batch-old')).toMatchObject({
      uom: 'kg',
      quantityScale: 0,
      documentUnit: 'NOS',
    });
    expect(results.find((row) => row.inventoryBatchId === 'batch-new')).toMatchObject({
      uom: 'kg',
      quantityScale: 3,
      documentUnit: 'KGS',
    });
  });

  it('answers a part quantity an old snapshot cannot sell with its own message', async () => {
    snapshotDb.getUsableCustomers.mockResolvedValue([]);
    finalization.finalizeAndQueue.mockResolvedValue({
      ok: false,
      reason: 'QUANTITY_PRECISION_EXCEEDED',
    });

    const service = setup();
    await service.refreshSnapshot();
    const result = await service.submitOfflineSale(buildSubmitPayload(null));

    expect(result).toEqual({ ok: false, errorKey: 'sales.newSale.offline.blockQuantityPrecision' });
  });

  it('discards checkout after leaving and returning to the same owner during auth verification', async () => {
    const service = setup();
    const context = TestBed.inject(ShopContextService);
    const owner = { userId: 'user-1', shopId: 'shop-1' };
    authService.session.mockReturnValue({ ...activeSession, user: { id: owner.userId } } as AuthSession);
    context.initialize(owner);
    authService.canUseOfflineSalesAuthGrace.mockImplementationOnce(async () => {
      context.transition(null, 'sign-out', () => {});
      context.transition(owner, 'sign-in', () => {});
      return true;
    });
    finalization.finalizeAndQueue.mockResolvedValue({ ok: false, reason: 'INVOICE_UNAVAILABLE' });
    expect((await service.submitOfflineSale(buildSubmitPayload(null))).ok).toBe(false);
    expect(finalization.finalizeAndQueue).not.toHaveBeenCalled();
  });

  it('persists a detached sale count only for its issuing shop', async () => {
    const service = setup();
    const context = TestBed.inject(ShopContextService);
    const owner = { userId: 'user-1', shopId: 'shop-1' };
    context.initialize(owner);
    authService.session.mockReturnValue({ ...activeSession, user: { id: owner.userId } } as AuthSession);
    const next = { ...makeBaseSettings(), shopId: 'shop-2' };
    finalization.finalizeAndQueue.mockImplementationOnce(async () => {
      context.transition({ ...owner, shopId: next.shopId }, 'scope', () => {});
      service.offlineDeviceSettings.set(next);
      service.offlineInvoiceRemaining.set(82);
      return { ok: true, payload: { pricing: { totals: { grandTotal: 10 } } } as never, remainingInvoiceCount: 4 };
    });
    const result = await service.submitOfflineSale(buildSubmitPayload(null));
    expect(settingsStorage.updateSettings).toHaveBeenCalledWith(owner.shopId, expect.any(Function));
    expect(settingsStorage.updateSettings.mock.results[0].value.lastReservedLease.remainingCount).toBe(4);
    expect(service.offlineDeviceSettings()).toBe(next);
    expect(service.offlineInvoiceRemaining()).toBe(82);
    expect(result.ok).toBe(false);
  });

  it('uses the adopted lease after reconnect even when the open till cached an exhausted lease', async () => {
    const service = setup();
    const old = makeBaseSettings();
    old.lastReservedLease.remainingCount = 0;
    service.offlineDeviceSettings.set(old);
    service.snapshotCompletedAt.set('2020-01-01T00:00:00.000Z');
    const refreshed = makeBaseSettings();
    refreshed.lastReservedLease.leaseId = 'renewed';
    refreshed.lastReservedLease.fiscalYear = '2027-28';
    settingsStorage.loadSettings.mockReturnValue(refreshed);
    finalization.finalizeAndQueue.mockResolvedValue({ ok: false, reason: 'TILL_CONTEXT_INVALID' });
    await service.submitOfflineSale(buildSubmitPayload(null));
    expect(finalization.finalizeAndQueue).toHaveBeenCalledWith(expect.objectContaining({ fiscalYear: '2027-28' }));
  });

  it('submits a sale when payload is valid', async () => {
    snapshotDb.getUsableCustomers.mockResolvedValue([
      { customerId: 'customer-1', name: 'Alice', phoneNumber: '9999999999' },
    ]);
    finalization.finalizeAndQueue.mockResolvedValue({
      ok: true,
      payload: {
        clientSaleId: 'client-1',
        idempotencyKey: 'off-1',
        shopId: 'shop-1',
        deviceId: 'device-1',
        invoiceNumber: 'INV-1',
        soldAt: new Date().toISOString(),
        pricing: { totals: { grandTotal: 100 } },
        paymentMethod: 1,
        customerId: 'customer-1',
        customerName: 'Alice',
        customerPhone: '9999999999',
      } as never,
      remainingInvoiceCount: 4,
    });

    const service = setup();
    const result: OfflineSaleSubmitResult = await service.submitOfflineSale(
      buildSubmitPayload('customer-1'),
    );

    expect(result.ok).toBe(true);
    const confirmation = result.ok ? result.confirmation : null;
    expect(confirmation?.invoiceNumber).toBe('INV-1');
    expect(service.offlineInvoiceRemaining()).toBe(4);
    expect(finalization.finalizeAndQueue).toHaveBeenCalledTimes(1);
  });

  it('returns auth-grace error when auth grace check fails', async () => {
    authService.canUseOfflineSalesAuthGrace.mockResolvedValue(false);
    snapshotDb.getUsableCustomers.mockResolvedValue([
      { customerId: 'customer-1', name: 'Alice', phoneNumber: '9999999999' },
    ]);
    finalization.finalizeAndQueue.mockResolvedValue({
      ok: false,
      reason: 'INVOICE_UNAVAILABLE',
    } as never);

    const service = setup();
    const result = await service.submitOfflineSale(buildSubmitPayload('customer-1'));

    expect(result.ok).toBe(false);
    expect(result).toEqual({ ok: false, errorKey: 'sales.newSale.offline.blockAuthGraceInvalid' });
    expect(finalization.finalizeAndQueue).not.toHaveBeenCalled();
  });

  it.each([
    [{ ok: false, reason: 'OFFLINE_PERMIT_INVALID' }, { errorKey: 'sales.newSale.offline.blockPermitInvalid' }],
    [{ ok: false, reason: 'OFFLINE_CLOCK_INCONSISTENT' }, { errorKey: 'sales.newSale.offline.blockClockInconsistent' }],
    [
      { ok: false, reason: 'OFFLINE_PERMIT_EXPIRED', reconnectBy: '2026-11-22T12:00:00.000000Z' },
      { errorKey: 'sales.newSale.offline.blockPermitExpired', reconnectBy: '2026-11-22T12:00:00.000000Z' },
    ],
  ])('explains a refused offline permission and keeps the verified deadline (%o)', async (refusal, expected) => {
    snapshotDb.getUsableCustomers.mockResolvedValue([
      { customerId: 'customer-1', name: 'Alice', phoneNumber: '9999999999' },
    ]);
    finalization.finalizeAndQueue.mockResolvedValue(refusal as never);

    const service = setup();
    const result = await service.submitOfflineSale(buildSubmitPayload('customer-1'));

    expect(result).toEqual({ ok: false, ...expected });
  });

  it.each([
    [
      { ok: false, reason: 'SELLER_PROFILE_UNAVAILABLE' },
      'sales.newSale.offline.blockSellerProfileUnavailable',
    ],
    [
      { ok: false, reason: 'CUSTOMER_UNAVAILABLE' },
      'sales.newSale.offline.blockCustomerUnavailable',
    ],
    [
      { ok: false, reason: 'DOCUMENT_UNAVAILABLE', errorCode: 'Invoice.HsnRequired' },
      'errors.invoice.hsnRequired',
    ],
    [
      { ok: false, reason: 'DOCUMENT_UNAVAILABLE', errorCode: 'Invoice.Unknown' },
      'sales.newSale.offline.blockDocumentUnavailable',
    ],
  ])('explains a sale the device cannot issue (%o)', async (refusal, errorKey) => {
    snapshotDb.getUsableCustomers.mockResolvedValue([
      { customerId: 'customer-1', name: 'Alice', phoneNumber: '9999999999' },
    ]);
    finalization.finalizeAndQueue.mockResolvedValue(refusal as never);

    const service = setup();
    const result = await service.submitOfflineSale(buildSubmitPayload('customer-1'));

    expect(result).toEqual({ ok: false, errorKey });
  });

  it('flags a stored lease that froze no seller profile, so the device is re-enabled while still online', async () => {
    leaseDb.loadLease.mockResolvedValue({ leaseId: 'lease-1', sellerProfile: undefined } as never);
    const service = setup();

    await service.refreshSnapshot();

    expect(service.offlineLeaseNeedsRenewal()).toBe(true);
  });

  it('does not flag a lease that carries its seller profile, or a device without offline billing', async () => {
    const service = setup();
    await service.refreshSnapshot();
    expect(service.offlineLeaseNeedsRenewal()).toBe(false);

    settingsStorage.loadSettings.mockReturnValue({ ...makeBaseSettings(), enabled: false });
    leaseDb.loadLease.mockResolvedValue({ leaseId: 'lease-1' } as never);
    await service.refreshSnapshot();
    expect(service.offlineLeaseNeedsRenewal()).toBe(false);
  });

  it('keeps recorded cost through batch picker into offline preview economics and keeps service cost at zero', async () => {
    const [baseBatch] = await snapshotDb.getUsableBatches('shop-1');
    snapshotDb.getUsableBatches.mockResolvedValue([
      {
        ...baseBatch,
        batchId: 'batch-pack',
        itemId: 'item-pack',
        itemName: 'Tea Pack',
        barcode: 'TEA-100',
        batchNumber: 'LOT-TEA',
        quantity: 10,
        physicalQuantity: 10,
        availableQuantity: 10,
        costPrice: 60,
        salesPrice: 120,
        mrp: 130,
        taxRatePercent: 5,
        taxIncluded: false,
        uom: 'PCS',
        quantityScale: 0,
        documentUnit: 'NOS',
      },
    ]);
    snapshotDb.getUsableServices.mockResolvedValue([
      {
        serviceId: 'svc-1',
        code: 'SVC-1',
        name: 'Tea Gift Wrap',
        price: 120,
        hsnCode: '9988',
        taxRatePercent: 5,
        taxIncluded: false,
      },
    ]);
    snapshotDb.getUsableDiscountRules.mockResolvedValue([]);

    const service = setup();
    const cartState = TestBed.inject(SaleCartStateService);
    const matches = await service.searchOfflineCatalog('tea');
    const batchResult = requiredValue(matches.find((row) => row.lineType === 'goods'));
    const serviceResult = requiredValue(matches.find((row) => row.lineType === 'service'));

    const pickedBatch = goodsSellableToBatch(batchToGoodsSellable(batchResult));
    expect(cartState.addBatchToCart(pickedBatch, 1).added).toBe(true);

    const preview = await service.buildOfflinePreview(cartState.cart(), {
      paymentMethod: 1,
      paidAmount: 126,
      customerId: null,
      customerName: null,
      customerPhone: null,
      saleDiscountType: 0,
      saleDiscountValue: 0,
    });

    expect(preview.lines).toHaveLength(1);
    expect(preview.lines[0].economics?.economicCost).toBe(60);
    expect(preview.lines[0].economics?.grossProfit).toBe(60);
    expect(preview.lines[0].maxAllowedItemDiscountFlat).toBe(60);

    expect(serviceResult.costPrice).toBe(0);
    const servicePricing = priceOfflineService(serviceResult);
    const serviceEconomics = evaluateOfflineSaleEconomics(servicePricing).lines[0];
    expect(serviceEconomics.economicCost).toBe(0);
    expect(serviceEconomics.grossProfit).toBe(120);
  });

  function priceOfflineService(serviceResult: AvailableBatchDto) {
    return calculateOfflineFrozenSale({
      soldAt: '2026-11-08T12:00:00Z',
      paymentMethod: 1,
      paidAmount: 126,
      customerId: null,
      customerName: null,
      customerPhone: null,
      saleDiscount: { type: 0, value: 0 },
      rules: [],
      lines: [
        {
          clientLineId: 'svc-line-1',
          inventoryBatchId: 'batch-pack',
          itemId: 'svc-1',
          barcode: serviceResult.barcode,
          itemName: serviceResult.itemName,
          batchNumber: '',
          quantity: 1,
          salesPrice: serviceResult.salesPrice,
          mrp: 0,
          costPrice: 60,
          taxRatePercent: serviceResult.taxRatePercent,
          taxIncluded: serviceResult.taxIncluded,
          itemDiscount: { type: 0, value: 0 },
          hsnCode: serviceResult.hsnCode ?? null,
          lineType: 'service',
          serviceId: serviceResult.serviceId,
        },
      ],
    });
  }
});
