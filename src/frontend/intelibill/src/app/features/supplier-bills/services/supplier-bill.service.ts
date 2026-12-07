import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type {
  SupplierBillDetail,
  SupplierBillPage,
  SupplierBillPreviewRequest,
  SupplierBillQuery,
  SupplierBillRecordRequest,
  SupplierBillVoidRequest,
  SupplierBillWriteResult,
  UnbilledReceiptLotPage,
  UnbilledReceiptLotQuery,
} from '@intelibill/api';
import { catchError, map, of, throwError } from 'rxjs';

import { API_BASE_URL, FINANCIAL_OPERATION_ENDPOINTS, SUPPLIER_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { requirePaymentOutcome, type FinancialOperationLookup } from '../../../core/services/financial-operation-intent.service';

const BILLS = `${API_BASE_URL}/supplier-bills`;

export interface BillSupplierOption {
  readonly supplierId: string;
  readonly name: string;
}

export type BillWritePayload =
  | { readonly kind: 'record'; readonly request: SupplierBillRecordRequest }
  | { readonly kind: 'void'; readonly billId: string; readonly request: SupplierBillVoidRequest };

export interface BillWriteIntent {
  readonly operationKey: string;
  readonly payload: BillWritePayload;
}

@Injectable({ providedIn: 'root' })
export class SupplierBillService {
  private readonly http = inject(HttpClient);

  suppliers(scope: ScopeOwner) {
    return this.http.get<readonly BillSupplierOption[]>(SUPPLIER_ENDPOINTS.list, {
      params: new HttpParams().set('include_system', false),
      context: scopedRequestContext(scope),
    });
  }

  list(scope: ScopeOwner, query: SupplierBillQuery) {
    return this.http.get<SupplierBillPage>(BILLS, { params: billParams(query), context: scopedRequestContext(scope) });
  }

  detail(scope: ScopeOwner, billId: string) {
    return this.http.get<SupplierBillDetail>(this.billUrl(billId), { context: scopedRequestContext(scope) });
  }

  lots(scope: ScopeOwner, query: UnbilledReceiptLotQuery) {
    return this.http.get<UnbilledReceiptLotPage>(`${BILLS}/unbilled-lots/page`, {
      params: billParams(query),
      context: scopedRequestContext(scope),
    });
  }

  preview(scope: ScopeOwner, request: SupplierBillPreviewRequest) {
    return this.http.post<SupplierBillDetail>(`${BILLS}/preview`, request, { context: scopedRequestContext(scope) });
  }

  send(scope: ScopeOwner, { payload }: BillWriteIntent) {
    const url = payload.kind === 'record' ? BILLS : `${this.billUrl(payload.billId)}/void`;
    return this.http.post<SupplierBillWriteResult>(url, payload.request, { context: scopedRequestContext(scope) })
      .pipe(map((result) => requireBillOutcome(result, payload)));
  }

  check(scope: ScopeOwner, { operationKey, payload }: BillWriteIntent) {
    const type = payload.kind === 'record' ? 'supplier-bill-record' : 'supplier-bill-void';
    const target = payload.kind === 'record' ? payload.request.supplierId : payload.billId;
    return this.http.get<FinancialOperationLookup<SupplierBillWriteResult>>(
      FINANCIAL_OPERATION_ENDPOINTS.lookup(type, operationKey),
      { context: scopedRequestContext(scope) },
    ).pipe(
      map((lookup) => {
        const result = requirePaymentOutcome({ ...lookup, targetId: lookup.targetId.toLowerCase() }, type, operationKey,
          target.toLowerCase());
        return requireBillOutcome(result, payload);
      }),
      catchError((error: unknown) =>
        error instanceof HttpErrorResponse && error.status === 404 ? of(null) : throwError(() => error),
      ),
    );
  }

  private billUrl(billId: string): string {
    return `${BILLS}/${encodeURIComponent(billId)}`;
  }
}

function billParams(query: SupplierBillQuery | UnbilledReceiptLotQuery): HttpParams {
  let params = new HttpParams();
  for (const [key, value] of Object.entries(query)) {
    if (value) params = params.set(key, value);
  }
  return params;
}

function requireBillOutcome(result: SupplierBillWriteResult, payload: BillWritePayload): SupplierBillWriteResult {
  if (!isBillWriteResult(result) || (payload.kind === 'void' && result.id.toLowerCase() !== payload.billId.toLowerCase())) {
    throw new Error('Supplier bill outcome does not match its operation.');
  }
  return result;
}

export function isBillWriteResult(result: unknown): result is SupplierBillWriteResult {
  return typeof result === 'object' && result !== null && 'id' in result && typeof result.id === 'string'
    && /^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i.test(result.id);
}
