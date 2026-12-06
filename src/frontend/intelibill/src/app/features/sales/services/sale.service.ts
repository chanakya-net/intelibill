import { TillSourceService } from '../../tills/services/till-source.service';
import { firstValueFrom, map } from 'rxjs';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { CREDIT_NOTE_ENDPOINTS, SALE_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import type {
  CreditNotePrintDto,
  CreditNotesQueryParams,
  CreditNotesResultDto,
  CreditNoteVerifyResponseDto,
  GstCreditNoteDocumentDto,
  InvoiceLeaseDto,
  OfflineSalesSyncRequest,
  OfflineSalesSyncResponseDto,
  ProfitLossReportQueryParams,
  ProfitLossReportResultDto,
  SalesHistoryQueryParams,
  SalesHistoryResultDto,
  PreviewSaleRequest,
  PreviewSaleReturnRequest,
  RecordSaleRequest,
  RecordSaleReturnRequest,
  ReserveInvoiceLeaseRequest,
  SaleDto,
  SalePreviewDto,
  SaleReturnPreviewDto,
  SellableDto,
  VoidCreditNoteRequest,
  VoidSaleReturnRequest,
} from './sale.models';

export * from './sale.models';

@Injectable({ providedIn: 'root' })
export class SaleService {
  private readonly http = inject(HttpClient);
  private readonly tillSources = inject(TillSourceService);

  /** With an `owner`, the sale is only ever sent as that user and shop (see `REQUEST_SCOPE`). */
  recordSale(request: RecordSaleRequest, owner?: ScopeOwner): Observable<SaleDto> {
    return this.http.post<SaleDto>(
      SALE_ENDPOINTS.record,
      request,
      owner ? { context: scopedRequestContext(owner) } : undefined,
    );
  }

  reserveInvoiceLease(request: ReserveInvoiceLeaseRequest, owner?: ScopeOwner): Observable<InvoiceLeaseDto> {
    return this.http.post<InvoiceLeaseDto>(SALE_ENDPOINTS.reserveInvoiceLease, request,
      owner ? { context: scopedRequestContext(owner) } : undefined);
  }

  /** With an `owner`, the batch is only ever sent as that user and shop (see `REQUEST_SCOPE`). */
  syncOfflineSales(
    request: OfflineSalesSyncRequest,
    owner?: ScopeOwner,
  ): Observable<OfflineSalesSyncResponseDto> {
    return this.http.post<OfflineSalesSyncResponseDto>(
      SALE_ENDPOINTS.offlineSync,
      request,
      owner ? { context: scopedRequestContext(owner) } : undefined,
    );
  }

  previewSale(request: PreviewSaleRequest): Observable<SalePreviewDto> {
    return this.http.post<SalePreviewDto>(SALE_ENDPOINTS.preview, request);
  }

  getSales(params?: SalesHistoryQueryParams): Observable<SalesHistoryResultDto> {
    let requestParams = new HttpParams();

    if (params?.from) requestParams = requestParams.set('from', params.from);
    if (params?.to) requestParams = requestParams.set('to', params.to);
    if (params?.search) requestParams = requestParams.set('search', params.search);
    if (params?.status) requestParams = requestParams.set('status', params.status);
    if (params?.page !== undefined)
      requestParams = requestParams.set('page', params.page.toString());
    if (params?.pageSize !== undefined)
      requestParams = requestParams.set('pageSize', params.pageSize.toString());

    return this.http.get<SalesHistoryResultDto>(SALE_ENDPOINTS.list, { params: requestParams });
  }

  getSaleById(saleId: string): Observable<SaleDto> {
    return this.http.get<SaleDto>(SALE_ENDPOINTS.detail(saleId));
  }

  getSaleByIdempotencyKey(idempotencyKey: string): Observable<SaleDto> {
    return this.http.get<SaleDto>(SALE_ENDPOINTS.byIdempotencyKey(idempotencyKey));
  }

  previewSaleReturn(
    saleId: string,
    request: PreviewSaleReturnRequest,
  ): Observable<SaleReturnPreviewDto> {
    return this.http.post<SaleReturnPreviewDto>(
      `${SALE_ENDPOINTS.detail(saleId)}/returns/preview`,
      request,
    );
  }

  recordSaleReturn(saleId: string, request: RecordSaleReturnRequest): Observable<SaleDto> {
    return this.tillSources.post<SaleDto>(
      `/sales/${saleId}/returns`,
      'sale-return',
      saleId,
      request.operationKey ?? crypto.randomUUID(),
      request,
      async (response) => {
        const identity = response as { saleReturnId?: string; saleId?: string };
        if (!identity.saleReturnId || identity.saleId !== saleId)
          throw new Error('Return receipt identity does not match its frozen sale.');
        return firstValueFrom(
          this.http.get<SaleDto>(
            SALE_ENDPOINTS.detail(saleId),
            request.tillOwner ? { context: scopedRequestContext(request.tillOwner) } : undefined,
          ),
        );
      },
    );
  }

  voidSaleReturn(saleReturnId: string, request: VoidSaleReturnRequest): Observable<void> {
    return this.tillSources
      .post<void>(
        `/sales/returns/${saleReturnId}/void`,
        'sale-return-void',
        saleReturnId,
        'void',
        request,
        async (response) => {
          const saved = response as { saleReturnId?: string; saleId?: string };
          if (saved.saleReturnId !== saleReturnId || !saved.saleId)
            throw new Error('Return void receipt identity mismatch.');
          return undefined;
        },
      )
      .pipe(map(() => undefined));
  }

  voidCreditNote(code: string, request: VoidCreditNoteRequest): Observable<void> {
    return this.http.post<void>(CREDIT_NOTE_ENDPOINTS.void(code), request);
  }

  getProfitLossReport(params?: ProfitLossReportQueryParams): Observable<ProfitLossReportResultDto> {
    let requestParams = new HttpParams();

    if (params?.from) requestParams = requestParams.set('from', params.from);
    if (params?.to) requestParams = requestParams.set('to', params.to);
    if (params?.type) requestParams = requestParams.set('type', params.type);
    if (params?.search) requestParams = requestParams.set('search', params.search);
    if (params?.page !== undefined)
      requestParams = requestParams.set('page', params.page.toString());
    if (params?.pageSize !== undefined)
      requestParams = requestParams.set('pageSize', params.pageSize.toString());

    return this.http.get<ProfitLossReportResultDto>(SALE_ENDPOINTS.profitLoss, {
      params: requestParams,
    });
  }

  getSellables(searchTerm: string): Observable<SellableDto[]> {
    return this.http.get<SellableDto[]>(SALE_ENDPOINTS.sellables(searchTerm), { params: { includeUnavailable: true } });
  }

  verifyCreditNote(code: string): Observable<CreditNoteVerifyResponseDto> {
    return this.http.get<CreditNoteVerifyResponseDto>(CREDIT_NOTE_ENDPOINTS.detail(code));
  }

  getCreditNotes(params?: CreditNotesQueryParams): Observable<CreditNotesResultDto> {
    let requestParams = new HttpParams();

    if (params?.search) requestParams = requestParams.set('search', params.search);
    if (params?.status) requestParams = requestParams.set('status', params.status);
    if (params?.page !== undefined)
      requestParams = requestParams.set('page', params.page.toString());
    if (params?.pageSize !== undefined)
      requestParams = requestParams.set('pageSize', params.pageSize.toString());

    return this.http.get<CreditNotesResultDto>(CREDIT_NOTE_ENDPOINTS.list, {
      params: requestParams,
    });
  }

  getCreditNotePrintByCode(code: string): Observable<CreditNotePrintDto> {
    return this.http.get<CreditNotePrintDto>(SALE_ENDPOINTS.creditNotePrintByCode(code));
  }

  getSaleReturnCreditNote(saleReturnId: string): Observable<GstCreditNoteDocumentDto> {
    return this.http.get<GstCreditNoteDocumentDto>(
      `${SALE_ENDPOINTS.list}/returns/${encodeURIComponent(saleReturnId)}/credit-note`,
    );
  }
}
