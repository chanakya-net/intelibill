import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';

import { map, Observable } from 'rxjs';

import {
  API_BASE_URL,
  FINANCIAL_OPERATION_ENDPOINTS,
  ITEM_BARCODE_ENDPOINTS,
  INVENTORY_ENDPOINTS,
  ITEM_ENDPOINTS,
} from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { parseDateOnlyAsLocalDate } from '../../../shared/utils/date-time.util';
import type { FinancialOperationLookup } from '../../../core/services/financial-operation-intent.service';
import { RECEIPT_COST_CORRECTION } from './receipt-cost-correction-draft.service';
import type { InventoryBatchPage, InventoryBatchPageQuery } from './inventory-batch-directory.models';
import type {
  AddInventoryBatchRequest,
  AddInventoryBatchResponse,
  AddInventoryBatchRowRequest,
  AdjustInventoryBatchRequest,
  CountInventoryBatchRequest,
  CountInventoryBatchResponse,
  AdjustInventoryBatchResponse,
  AvailableBatchDto,
  HsnLookupResult,
  InventoryAdjustmentHistoryQuery,
  InventoryAdjustmentHistoryResponse,
  InventoryBatchDto,
  InventoryCatalogQuery,
  InventoryCatalogResponse,
  BarcodeLabelPrintRequest,
  GenerateItemBarcodeResponse,
  Item,
  ProductDetailsDto,
  CorrectReceiptCostRequest,
  CorrectReceiptCostResponse,
  UpdateBatchPricesRequest,
  UpdateBatchPricesResponse,
  UpdateItemRequest,
  VoidInventoryAdjustmentRequest,
  VoidInventoryAdjustmentResponse,
  AddItemRequest,
} from './inventory.models';

@Injectable({ providedIn: 'root' })
export class InventoryService {
  private readonly http = inject(HttpClient);

  getItems(query: InventoryCatalogQuery): Observable<InventoryCatalogResponse> {
    let params = new HttpParams()
      .set('search', query.search)
      .set('status', query.status)
      .set('pageNumber', query.pageNumber)
      .set('pageSize', query.pageSize);
    if (query.gstGap) {
      params = params.set('gstGap', query.gstGap);
    }

    return this.http.get<InventoryCatalogResponse>(ITEM_ENDPOINTS.list, { params });
  }

  addItem(payload: AddItemRequest): Observable<Item> {
    return this.http.post<Item>(ITEM_ENDPOINTS.add, payload);
  }

  updateItem(itemId: string, payload: UpdateItemRequest): Observable<void> {
    return this.http.patch<void>(ITEM_ENDPOINTS.update(itemId), payload);
  }

  generateItemBarcode(): Observable<GenerateItemBarcodeResponse> {
    return this.http.post<GenerateItemBarcodeResponse>(ITEM_BARCODE_ENDPOINTS.generate, {});
  }

  printBarcodeLabels(payload: BarcodeLabelPrintRequest): Observable<HttpResponse<Blob>> {
    return this.http.post(ITEM_BARCODE_ENDPOINTS.printLabels, payload, {
      responseType: 'blob',
      observe: 'response',
    }) as Observable<HttpResponse<Blob>>;
  }

  getProductDetailsByNameOrBarcode(
    name: string | undefined,
    barcode: string | undefined,
  ): Observable<ProductDetailsDto> {
    const params = new URLSearchParams();
    if (name) {
      params.append('name', name);
    }
    if (barcode) {
      params.append('barcode', barcode);
    }
    return this.http.get<ProductDetailsDto>(`${ITEM_ENDPOINTS.list}/details?${params.toString()}`);
  }

  lookupHsn(productName: string): Observable<HsnLookupResult> {
    return this.http.post<HsnLookupResult>(`${API_BASE_URL}/hsn/lookup`, { productName });
  }

  /** With an `owner`, the chunk is only ever sent as that user and shop (see `REQUEST_SCOPE`). */
  addInventoryBatch(payload: AddInventoryBatchRequest, owner?: ScopeOwner): Observable<AddInventoryBatchResponse> {
    return this.http.post<AddInventoryBatchResponse>(
      INVENTORY_ENDPOINTS.inboundBatch,
      payload,
      owner ? { context: scopedRequestContext(owner) } : undefined,
    );
  }

  getInventoryBatches(): Observable<readonly InventoryBatchDto[]> {
    return this.http.get<readonly InventoryBatchDto[]>(`${API_BASE_URL}/inventory/batches`);
  }

  getInventoryBatchPage(query: InventoryBatchPageQuery, owner: ScopeOwner): Observable<InventoryBatchPage> {
    let params = new HttpParams()
      .set('pageNumber', query.pageNumber)
      .set('pageSize', query.pageSize);
    if (query.status) params = params.set('status', query.status);
    if (query.batchId) params = params.set('batchId', query.batchId);
    const search = query.search?.trim();
    if (search) params = params.set('search', search);
    const from = this.localDateStart(query.fromDate);
    if (from) params = params.set('from', from.toISOString());
    const to = this.localDateStart(query.toDate);
    if (to) {
      to.setDate(to.getDate() + 1);
      params = params.set('to', to.toISOString());
    }

    return this.http.get<InventoryBatchPage>(`${API_BASE_URL}/inventory/batches/page`, {
      params,
      context: scopedRequestContext(owner),
    });
  }

  getInventoryBatch(batchId: string, owner: ScopeOwner): Observable<InventoryBatchDto | null> {
    return this.getInventoryBatchPage({ pageNumber: 1, pageSize: 1, batchId }, owner)
      .pipe(map(page => page.items[0] ?? null));
  }

  private localDateStart(iso: string | undefined): Date | null {
    if (!iso) return null;
    const date = parseDateOnlyAsLocalDate(iso);
    return Number.isNaN(date.getTime()) ? null : date;
  }

  /** Changes retail prices and lot details in place; stock and the supplier payable are untouched. */
  updateBatchPrices(
    batchId: string,
    payload: UpdateBatchPricesRequest,
  ): Observable<UpdateBatchPricesResponse> {
    return this.http.put<UpdateBatchPricesResponse>(
      `${API_BASE_URL}/inventory/batches/${batchId}/prices`,
      payload,
    );
  }

  /** Posts only the difference between the receipt's current and revised total to the supplier. */
  correctReceiptCost(
    receiptValueId: string,
    payload: CorrectReceiptCostRequest,
    owner: ScopeOwner,
  ): Observable<CorrectReceiptCostResponse> {
    return this.http.post<CorrectReceiptCostResponse>(
      `${API_BASE_URL}/inventory/receipts/${receiptValueId}/cost-corrections`,
      payload,
      { context: scopedRequestContext(owner) },
    );
  }

  lookupReceiptCostCorrection(
    operationKey: string, owner: ScopeOwner,
  ): Observable<FinancialOperationLookup<CorrectReceiptCostResponse>> {
    return this.http.get<FinancialOperationLookup<CorrectReceiptCostResponse>>(
      FINANCIAL_OPERATION_ENDPOINTS.lookup(RECEIPT_COST_CORRECTION, operationKey),
      { context: scopedRequestContext(owner) },
    );
  }

  voidInventoryBatch(batchId: string): Observable<void> {
    return this.http.post<void>(`${API_BASE_URL}/inventory/batches/${batchId}/void`, {});
  }

  countInventoryBatch(
    batchId: string,
    payload: CountInventoryBatchRequest,
  ): Observable<CountInventoryBatchResponse> {
    return this.http.post<CountInventoryBatchResponse>(
      `${API_BASE_URL}/inventory/batches/${batchId}/count`,
      payload,
    );
  }

  adjustInventoryBatch(
    batchId: string,
    payload: AdjustInventoryBatchRequest,
  ): Observable<AdjustInventoryBatchResponse> {
    return this.http.post<AdjustInventoryBatchResponse>(
      `${API_BASE_URL}/inventory/batches/${batchId}/adjust`,
      payload,
    );
  }

  getAdjustmentHistory(
    query: InventoryAdjustmentHistoryQuery,
  ): Observable<InventoryAdjustmentHistoryResponse> {
    let params = new HttpParams()
      .set('pageNumber', query.pageNumber)
      .set('pageSize', query.pageSize);

    if (query.itemId) params = params.set('itemId', query.itemId);
    if (query.batchId) params = params.set('batchId', query.batchId);
    if (query.direction) params = params.set('direction', query.direction);
    if (query.reason) params = params.set('reason', query.reason);
    if (query.from) params = params.set('from', query.from);
    if (query.to) params = params.set('to', query.to);
    if (query.includeVoided !== null && query.includeVoided !== undefined) {
      params = params.set('includeVoided', query.includeVoided);
    }

    return this.http.get<InventoryAdjustmentHistoryResponse>(
      `${API_BASE_URL}/inventory/adjustments`,
      { params },
    );
  }

  voidAdjustment(
    adjustmentId: string,
    payload: VoidInventoryAdjustmentRequest,
  ): Observable<VoidInventoryAdjustmentResponse> {
    return this.http.post<VoidInventoryAdjustmentResponse>(
      `${API_BASE_URL}/inventory/adjustments/${adjustmentId}/void`,
      payload,
    );
  }

  getAvailableBatchesBySearchTerm(searchTerm: string): Observable<readonly AvailableBatchDto[]> {
    return this.http.get<readonly AvailableBatchDto[]>(
      INVENTORY_ENDPOINTS.availableBatches(searchTerm),
    );
  }
}
