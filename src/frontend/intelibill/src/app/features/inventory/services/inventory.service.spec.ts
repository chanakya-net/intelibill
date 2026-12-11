/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import {
  API_BASE_URL,
  ITEM_BARCODE_ENDPOINTS,
  INVENTORY_ENDPOINTS,
  ITEM_ENDPOINTS,
} from '../../../core/auth/auth.constants';
import { REQUEST_SCOPE } from '../../../core/context/scoped-request';
import { InventoryService } from './inventory.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('InventoryService', () => {
  function setup(): { service: InventoryService; http: HttpTestingController } {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    return {
      service: TestBed.inject(InventoryService),
      http: TestBed.inject(HttpTestingController),
    };
  }

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('scopes receipt correction POST and recovery lookup to the frozen owner', () => {
    const { service, http } = setup();
    const owner = { userId: 'u', shopId: 's' };
    const body = { expectedVersion: 7, revisedTotalCost: 1100, reason: 'Invoice', operationKey: 'key/?' };
    service.correctReceiptCost('r', body, owner).subscribe();
    const post = http.expectOne(`${API_BASE_URL}/inventory/receipts/r/cost-corrections`);
    expect(post.request.method).toBe('POST');
    expect(post.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    expect(post.request.body).toEqual(body);
    post.flush({});

    service.lookupReceiptCostCorrection(body.operationKey, owner).subscribe();
    const get = http.expectOne(`${API_BASE_URL}/financial-operations/receipt-cost-correction/key%2F%3F`);
    expect(get.request.method).toBe('GET');
    expect(get.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    get.flush({});
    http.verify();
  });

  it('sends add item request to items endpoint', () => {
    const { service, http } = setup();

    service
      .addItem({
        name: 'Premium Tea',
        barcode: 'ABC123',
        description: null,
        uom: 'packet',
        isActive: true,
        hsnCode: '0902',
        defaultTaxRatePercent: 5,
      })
      .subscribe((item) => {
        expect(item.name).toBe('Premium Tea');
      });

    const request = http.expectOne(ITEM_ENDPOINTS.add);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'Premium Tea',
      barcode: 'ABC123',
      description: null,
      uom: 'packet',
      isActive: true,
      hsnCode: '0902',
      defaultTaxRatePercent: 5,
    });

    request.flush({
      id: 'item-1',
      name: 'Premium Tea',
      barcode: 'ABC123',
      description: null,
      uom: 'packet',
      isActive: true,
      currentStock: 0,
      unitPrice: 0,
      stockValueAtSalesPrice: 0,
      reorderLevel: 0,
      stockStatus: 'critical',
      hsnCode: '0902',
      defaultTaxRatePercent: 5,
      defaultTaxIncluded: false,
    });

    http.verify();
  });

  it('loads items from items endpoint with query params', () => {
    const { service, http } = setup();

    service.getItems({ search: 'tea', status: 'active', pageNumber: 2, pageSize: 10 }).subscribe((response) => {
      expect(response.items).toHaveLength(1);
      expect(response.items[0].name).toBe('Premium Tea');
      expect(response.totalCount).toBe(1);
      expect(response.summary.totalItems).toBe(1);
    });

    const request = http.expectOne(
      (req) => req.url === ITEM_ENDPOINTS.list && req.params.get('search') === 'tea'
    );
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('search')).toBe('tea');
    expect(request.request.params.get('status')).toBe('active');
    expect(request.request.params.get('pageNumber')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('10');

    request.flush({
      items: [
        {
          id: 'item-1',
          name: 'Premium Tea',
          barcode: 'ABC123',
          description: null,
          uom: 'packet',
          isActive: true,
          currentStock: 10,
          unitPrice: 95,
          stockValueAtSalesPrice: 950,
          reorderLevel: 5,
          stockStatus: 'inStock',
          hsnCode: '0902',
          defaultTaxRatePercent: 5,
          defaultTaxIncluded: false,
        },
      ],
      totalCount: 1,
      pageNumber: 2,
      pageSize: 10,
      summary: {
        totalItems: 1,
        activeItems: 1,
        inactiveItems: 0,
        runningLowStockCount: 0,
        criticalStockCount: 0,
        totalStockValueAtSalesPrice: 950,
      },
    });

    http.verify();
  });

  it('sends update item request to item update endpoint', () => {
    const { service, http } = setup();

    service
      .updateItem('item-1', {
        name: 'Updated Tea',
        barcode: 'ABC999',
        description: 'Updated description',
        uom: 'box',
        hsnCode: '0902',
        defaultTaxRatePercent: 12,
      })
      .subscribe();

    const request = http.expectOne(ITEM_ENDPOINTS.update('item-1'));
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({
      name: 'Updated Tea',
      barcode: 'ABC999',
      description: 'Updated description',
      uom: 'box',
      hsnCode: '0902',
      defaultTaxRatePercent: 12,
    });

    request.flush(null);

    http.verify();
  });

  it('sends add inventory batch request to inbound batch endpoint', () => {
    const { service, http } = setup();

    service
      .addInventoryBatch({
        operationKey: 'intake-1',
        items: [
          {
            clientRowId: 'row-1',
            itemName: 'Premium Tea',
            barcode: 'ABC123',
            itemDescription: null,
            hsnCode: null,
            uom: 'packet',
            batchNumber: 'BN-1',
            quantity: 5,
            totalPurchaseCost: 400,
            mrp: 100,
            salesPrice: 95,
            taxRatePercent: 5,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            referenceNumber: null,
            notes: null,
            performedAt: null,
          },
        ],
      })
      .subscribe((response) => {
        expect(response.requestedCount).toBe(1);
        expect(response.successCount).toBe(1);
        expect(response.failedCount).toBe(0);
      });

    const request = http.expectOne(INVENTORY_ENDPOINTS.inboundBatch);
    expect(request.request.method).toBe('POST');
    expect(request.request.body.items).toHaveLength(1);

    request.flush({
      requestedCount: 1,
      successCount: 1,
      failedCount: 0,
      succeeded: [
        {
          clientRowId: 'row-1',
          result: {
            itemId: 'item-1',
            itemName: 'Premium Tea',
            barcode: 'ABC123',
            inventoryBatchId: 'batch-1',
            batchNumber: 'BN-1',
            batchQuantity: 5,
            totalQuantity: 5,
            supplierId: null,
            stockTransactionId: 'tx-1',
            performedAt: '2026-04-11T00:00:00.000Z',
          },
        },
      ],
      failed: [],
    });

    http.verify();
  });

  it('lookupHsn_CallsCorrectEndpointWithProductName', () => {
    const { service, http } = setup();

    service.lookupHsn('Milk').subscribe((result) => {
      expect(result.suggestions).toHaveLength(1);
    });

    const request = http.expectOne(`${API_BASE_URL}/hsn/lookup`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ productName: 'Milk' });

    request.flush({ suggestions: [{ hsnCode: '0401', gstRate: 5 }] });

    http.verify();
  });

  it('lookupHsn_ReturnsEveryHsnAndGstRatePairInOrder', () => {
    const { service, http } = setup();
    const suggestions = [
      { hsnCode: '10063020', gstRate: 5 },
      { hsnCode: '10063020', gstRate: 0 },
      { hsnCode: '7108', gstRate: 0.25 },
    ];

    service.lookupHsn('Basmati rice').subscribe((result) => {
      expect(result.suggestions).toEqual(suggestions);
    });

    const request = http.expectOne(`${API_BASE_URL}/hsn/lookup`);
    expect(request.request.method).toBe('POST');
    request.flush({ suggestions });

    http.verify();
  });

  it('sends batch adjustment request to batch adjust endpoint', () => {
    const { service, http } = setup();

    service
      .adjustInventoryBatch('batch-1', {
        direction: 'Decrease',
        reason: 'Damaged',
        quantity: 2.5,
        performedAt: '2026-05-05T08:30:00.000Z',
        notes: 'Damaged during handling',
      })
      .subscribe((response) => {
        expect(response.adjustmentNumber).toBe('ADJ-0001');
        expect(response.batchQuantityBefore).toBe(10);
        expect(response.batchQuantityAfter).toBe(7.5);
        expect(response.costImpact).toBe(-250);
      });

    const request = http.expectOne(`${API_BASE_URL}/inventory/batches/batch-1/adjust`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 2.5,
      performedAt: '2026-05-05T08:30:00.000Z',
      notes: 'Damaged during handling',
    });

    request.flush({
      adjustmentId: 'adjustment-1',
      adjustmentNumber: 'ADJ-0001',
      quantity: 2.5,
      unitCost: 100,
      costImpact: -250,
      batchQuantityBefore: 10,
      batchQuantityAfter: 7.5,
      inventoryQuantityBefore: 25,
      inventoryQuantityAfter: 22.5,
      stockTransactionId: 'tx-1',
      performedAt: '2026-05-05T08:30:00.000Z',
    });

    http.verify();
  });

  it('addBatchRow_IncludesHsnCodeInPayload', () => {
    const { service, http } = setup();

    service
      .addInventoryBatch({
        operationKey: 'intake-1',
        items: [
          {
            clientRowId: 'row-1',
            itemName: 'Premium Tea',
            barcode: 'ABC123',
            itemDescription: null,
            hsnCode: '0401',
            uom: 'packet',
            batchNumber: 'BN-1',
            quantity: 5,
            totalPurchaseCost: 400,
            mrp: 100,
            salesPrice: 95,
            taxRatePercent: 5,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            referenceNumber: null,
            notes: null,
            performedAt: null,
          },
        ],
      })
      .subscribe();

    const request = http.expectOne(INVENTORY_ENDPOINTS.inboundBatch);
    expect(request.request.body.items[0].hsnCode).toBe('0401');

    request.flush({
      requestedCount: 1,
      successCount: 1,
      failedCount: 0,
      succeeded: [],
      failed: [],
    });

    http.verify();
  });

  it('sends void adjustment request to adjustment void endpoint', () => {
    const { service, http } = setup();

    service
      .voidAdjustment('adjustment-1', { reason: 'Duplicate stock count' })
      .subscribe((response) => {
        expect(response.adjustmentId).toBe('adjustment-1');
        expect(response.reversalStockTransactionId).toBe('tx-reversal-1');
      });

    const request = http.expectOne(`${API_BASE_URL}/inventory/adjustments/adjustment-1/void`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ reason: 'Duplicate stock count' });

    request.flush({
      adjustmentId: 'adjustment-1',
      reversalStockTransactionId: 'tx-reversal-1',
      batchQuantityBefore: 8,
      batchQuantityAfter: 10,
      inventoryQuantityBefore: 18,
      inventoryQuantityAfter: 20,
      voidedAt: '2026-05-05T09:00:00.000Z',
    });

    http.verify();
  });

  it('loads available batches for a search term', () => {
    const { service, http } = setup();

    service.getAvailableBatchesBySearchTerm('rice').subscribe((batches) => {
      expect(batches).toHaveLength(1);
      expect(batches[0].inventoryBatchId).toBe('batch-1');
    });

    const request = http.expectOne(INVENTORY_ENDPOINTS.availableBatches('rice'));
    expect(request.request.method).toBe('GET');

    request.flush([
      {
        barcode: '111',
        itemName: 'Rice',
        batchNumber: 'BATCH-001',
        inventoryBatchId: 'batch-1',
        quantity: 5,
        salesPrice: 100,
        mrp: 120,
        taxRatePercent: 5,
        taxIncluded: false,
        expiryDate: null,
      },
    ]);

    http.verify();
  });

  it('loads adjustment history with server-side filters and paging', () => {
    const { service, http } = setup();

    service
      .getAdjustmentHistory({
        pageNumber: 2,
        pageSize: 25,
        itemId: 'item-1',
        batchId: 'batch-1',
        direction: 'Decrease',
        reason: 'Damaged',
        from: '2026-05-01',
        to: '2026-05-05',
        includeVoided: true,
      })
      .subscribe((response) => {
        expect(response.totalCount).toBe(1);
        expect(response.items[0].adjustmentNumber).toBe('ADJ-0001');
      });

    const request = http.expectOne((req) => req.url === `${API_BASE_URL}/inventory/adjustments`);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('pageNumber')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('25');
    expect(request.request.params.get('itemId')).toBe('item-1');
    expect(request.request.params.get('batchId')).toBe('batch-1');
    expect(request.request.params.get('direction')).toBe('Decrease');
    expect(request.request.params.get('reason')).toBe('Damaged');
    expect(request.request.params.get('from')).toBe('2026-05-01');
    expect(request.request.params.get('to')).toBe('2026-05-05');
    expect(request.request.params.get('includeVoided')).toBe('true');

    request.flush({
      items: [
        {
          adjustmentId: 'adjustment-1',
          adjustmentNumber: 'ADJ-0001',
          itemId: 'item-1',
          itemName: 'Rice',
          barcode: '111',
          batchId: 'batch-1',
          batchNumber: 'BATCH-001',
          direction: 'Decrease',
          reason: 'Damaged',
          quantity: 2,
          unitCost: 100,
          costImpact: -200,
          batchQuantityBefore: 10,
          batchQuantityAfter: 8,
          inventoryQuantityBefore: 20,
          inventoryQuantityAfter: 18,
          performedAt: '2026-05-05T08:30:00.000Z',
          performedByUserId: 'user-1',
          performedByDisplayName: 'Test User',
          notes: 'Damaged',
          isVoided: false,
          voidedAt: null,
          voidedByUserId: null,
          voidedByDisplayName: null,
          voidReason: null,
          reversalStockTransactionId: null,
        },
      ],
      totalCount: 1,
      pageNumber: 2,
      pageSize: 25,
    });

    http.verify();
  });

  it('generates a new item barcode', () => {
    const { service, http } = setup();

    service.generateItemBarcode().subscribe((response) => {
      expect(response.barcode).toBe('IT-000123');
    });

    const request = http.expectOne(ITEM_BARCODE_ENDPOINTS.generate);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({});

    request.flush({ barcode: 'IT-000123' });
    http.verify();
  });

  it('sends barcode label print request as a blob response', () => {
    const { service, http } = setup();
    const requestPayload = {
      items: [
        {
          itemId: 'item-1',
          quantity: 2,
          inventoryBatchId: null,
        },
        {
          itemId: 'item-2',
          quantity: 1,
          inventoryBatchId: 'batch-2',
        },
      ],
    };

    service.printBarcodeLabels(requestPayload).subscribe((response) => {
      expect(response.status).toBe(200);
      expect(response.body).toBeInstanceOf(Blob);
    });

    const request = http.expectOne(ITEM_BARCODE_ENDPOINTS.printLabels);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual(requestPayload);
    expect(request.request.responseType).toBe('blob');

    request.flush(new Blob(['label']), { status: 200, statusText: 'OK' });
    http.verify();
  });
});
