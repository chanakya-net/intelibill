import { REQUEST_SCOPE } from '../../../core/context/scoped-request';
import { TestBed } from '@angular/core/testing';
import { HttpClient } from '@angular/common/http';
import { vi } from 'vitest';
import { of, firstValueFrom } from 'rxjs';

import type {
  PurchaseOrderListItem,
  PurchaseOrderListResult,
  ReceivePurchaseOrderRequest,
} from './purchase-order.service';
import {
  PurchaseOrderService,
} from './purchase-order.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('PurchaseOrderService', () => {
  const http = {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  };

  beforeEach(() => {
    http.get.mockReset();
    http.post.mockReset();
    http.put.mockReset();
    http.delete.mockReset();

    TestBed.configureTestingModule({
      providers: [PurchaseOrderService, { provide: HttpClient, useValue: http }],
    });
  });

  afterEach(() => TestBed.resetTestingModule());

  it('getPurchaseOrders passes filters as query params and returns paged result', async () => {
    const items: readonly PurchaseOrderListItem[] = [
      {
        purchaseOrderId: 'po1',
        purchaseOrderNumber: 'PO-2026-000001',
        status: 'Draft',
        supplierName: null,
        supplierReference: null,
        lineCount: 2,
        expectedQuantity: 5,
        receivedQuantity: 0,
        expectedTotal: 500,
        createdAt: '2026-06-01T00:00:00Z',
      },
    ];
    const response: PurchaseOrderListResult = {
      items,
      totalCount: 1,
      pageNumber: 1,
      pageSize: 20,
    };
    http.get.mockReturnValue(of(response));

    const service = TestBed.inject(PurchaseOrderService);
    const result = await firstValueFrom(
      service.getPurchaseOrders({
        search: 'rice',
        status: 'Draft',
        orderDateFrom: '2026-06-01',
        orderDateTo: '2026-06-30',
        page: 2,
        pageSize: 50,
      }),
    );

    expect(result).toEqual(response);
    const [, options] = http.get.mock.calls[0] as [
      string,
      { params: { get: (name: string) => string | null } },
    ];
    expect(options.params.get('search')).toBe('rice');
    expect(options.params.get('status')).toBe('Draft');
    expect(options.params.get('order_date_from')).toBe('2026-06-01');
    expect(options.params.get('order_date_to')).toBe('2026-06-30');
    expect(options.params.get('page')).toBe('2');
    expect(options.params.get('page_size')).toBe('50');
  });

  it('getPurchaseOrderDetail calls correct URL', async () => {
    const detail = {
      purchaseOrderId: 'po1',
      purchaseOrderNumber: 'PO-2026-000001',
      status: 'Draft' as const,
      supplierId: null,
      orderDate: null,
      expectedDeliveryDate: null,
      supplierReferenceNumber: null,
      notes: null,
      lines: [],
      expectedTotal: 0,
      createdAt: '2026-06-01T00:00:00Z',
    };
    http.get.mockReturnValue(of(detail));

    const service = TestBed.inject(PurchaseOrderService);
    const result = await firstValueFrom(service.getPurchaseOrderDetail('po1'));

    expect(result).toEqual(detail);
    expect(http.get).toHaveBeenCalledWith(expect.stringContaining('/purchase-orders/po1'));
  });

  it('createDraft calls POST with payload', async () => {
    const detail = {
      purchaseOrderId: 'po2',
      purchaseOrderNumber: 'PO-2026-000002',
      status: 'Draft' as const,
      supplierId: null,
      orderDate: null,
      expectedDeliveryDate: null,
      supplierReferenceNumber: null,
      notes: null,
      lines: [],
      expectedTotal: 0,
      createdAt: '2026-06-01T00:00:00Z',
    };
    http.post.mockReturnValue(of(detail));

    const service = TestBed.inject(PurchaseOrderService);
    const result = await firstValueFrom(
      service.createDraft({
        supplierId: null,
        orderDate: null,
        expectedDeliveryDate: null,
        supplierReferenceNumber: null,
        notes: null,
        supplierName: 'Acme Traders',
        supplierReference: 'SUP-REF-001',
        lines: [],
      }),
    );

    expect(result).toEqual(detail);
    expect(http.post).toHaveBeenCalledWith(expect.stringContaining('/purchase-orders'), {
      supplierId: null,
      orderDate: null,
      expectedDeliveryDate: null,
      supplierReferenceNumber: null,
      notes: null,
      supplierName: 'Acme Traders',
      supplierReference: 'SUP-REF-001',
      lines: [],
    });
  });

  it('updateDraft calls PUT with payload', async () => {
    const detail = {
      purchaseOrderId: 'po2',
      purchaseOrderNumber: 'PO-2026-000002',
      status: 'Draft' as const,
      supplierId: 'supplier-1',
      orderDate: '2026-06-01',
      expectedDeliveryDate: '2026-06-03',
      supplierReferenceNumber: 'SUP-7',
      notes: 'Updated',
      lines: [],
      expectedTotal: 0,
      createdAt: '2026-06-01T00:00:00Z',
    };
    const payload = {
      supplierId: 'supplier-1',
      orderDate: '2026-06-01',
      expectedDeliveryDate: '2026-06-03',
      supplierReferenceNumber: 'SUP-7',
      notes: 'Updated',
      lines: [],
    };
    http.put.mockReturnValue(of(detail));

    const service = TestBed.inject(PurchaseOrderService);
    const result = await firstValueFrom(service.updateDraft('po2', payload));

    expect(result).toEqual(detail);
    expect(http.put).toHaveBeenCalledWith(expect.stringContaining('/purchase-orders/po2'), payload);
  });

  it('receivePurchaseOrder posts one-line receipt payload to receipts endpoint', async () => {
    const detail = {
      purchaseOrderId: 'po2',
      purchaseOrderNumber: 'PO-2026-000002',
      status: 'PartiallyReceived' as const,
      supplierId: null,
      supplierName: null,
      supplierReference: null,
      receivedQuantity: 2,
      orderDate: null,
      expectedDeliveryDate: null,
      supplierReferenceNumber: null,
      notes: null,
      lines: [],
      expectedTotal: 100,
      createdAt: '2026-06-01T00:00:00Z',
      cancellationReason: null,
    };
    const payload: ReceivePurchaseOrderRequest = {
      referenceNumber: 'GRN-1',
      notes: 'Received at dock',
      receivedAt: null,
      lines: [
        {
          purchaseOrderLineId: 'line-1',
          barcode: 'IT-PO-001',
          batchNumber: 'BATCH-1',
          quantity: 2,
          totalPurchaseCost: 100,
          mrp: 70,
          salesPrice: 60,
          taxRatePercent: 5,
          taxIncluded: false,
          purchaseTaxIncluded: true,
          expiryDate: null,
          manufacturingDate: null,
        },
      ],
    };
    http.post.mockReturnValue(of(detail));

    const service = TestBed.inject(PurchaseOrderService);
    const result = await firstValueFrom(service.receivePurchaseOrder('po2', payload));

    expect(result).toEqual(detail);
    expect(http.post).toHaveBeenCalledWith(
      expect.stringContaining('/purchase-orders/po2/receipts'),
      payload,
    );
  });
  it('binds new sends and receipt lookups to the captured scope owner', () => {
    const service = TestBed.inject(PurchaseOrderService);
    const owner = { userId: 'u', shopId: 's' };
    const payload = {
      operationId: 'operation',
      referenceNumber: null,
      notes: null,
      receivedAt: null,
      lines: [],
    };
    http.post.mockReturnValue(of({}));
    http.get.mockReturnValue(of({}));
    service.receivePurchaseOrder('po', payload, owner);
    expect(http.post.mock.calls[0][2].context.get(REQUEST_SCOPE)).toEqual(owner);
    service.getReceiptOperation('operation', owner);
    expect(http.get.mock.calls[0][0]).toContain(
      '/financial-operations/purchase-order-receipt/operation',
    );
    expect(http.get.mock.calls[0][1].context.get(REQUEST_SCOPE)).toEqual(owner);
  });
});
