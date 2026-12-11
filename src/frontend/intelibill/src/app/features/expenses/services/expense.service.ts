import type { TillSettlementEvidence } from '../../tills/services/till.models';
import { type TillSourceFields, TillSourceService } from '../../tills/services/till-source.service';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { type Observable, catchError, forkJoin, map, of } from 'rxjs';

import type { ExpenseGstDto, ExpenseGstRequest, ExpenseGstSupplierOption } from './expense-gst.models';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import { EXPENSE_ENDPOINTS, SHOP_ENDPOINTS, SUPPLIER_ENDPOINTS } from '../../../core/auth/auth.constants';

export type ExpenseStatusFilter = 'all' | 'active' | 'voided';

export interface ExpenseListQuery {
  readonly search?: string;
  readonly status: ExpenseStatusFilter;
  readonly page: number;
  readonly pageSize: number;
}

export const DEFAULT_EXPENSE_QUERY: ExpenseListQuery = Object.freeze({
  status: 'all',
  page: 1,
  pageSize: 20,
});

export type ExpenseTreatment =
  | 'Unclassified'
  | 'Operating'
  | 'SupplierSettlement'
  | 'CapitalOrOtherExcluded';
export const EXPENSE_TREATMENT_CHOICES = [
  'Unclassified',
  'Operating',
  'CapitalOrOtherExcluded',
] as const;

export interface RecordExpenseRequest extends TillSourceFields {
  readonly gst?: ExpenseGstRequest | null;
  readonly treatment?: ExpenseTreatment;
  readonly categoryName: string;
  readonly amount: number;
  readonly paidTo: string;
  readonly description: string | null;
  readonly expenseDate: string; // ISO date string
}

export interface ExpenseDto {
  readonly gst?: ExpenseGstDto | null;
  readonly settlementEvidence?:
    | TillSettlementEvidence
    | null;
  readonly treatment?: ExpenseTreatment;
  readonly supplierLedgerEntryId?: string | null;
  readonly id: string;
  readonly shopId: string;
  readonly categoryId: string;
  readonly categoryName: string;
  readonly amount: number;
  readonly paidTo: string;
  readonly description: string | null;
  readonly expenseDate: string;
  readonly actorUserId: string;
  readonly isVoided: boolean;
  readonly originalExpenseId: string | null;
  readonly createdAt: string;
}

export interface ExpenseListItemDto {
  readonly treatment?: ExpenseTreatment;
  readonly id: string;
  readonly amount: number;
  readonly categoryName: string;
  readonly paidTo: string;
  readonly expenseDate: string;
  readonly isVoided: boolean;
}

export interface PaginatedExpenses {
  readonly items: readonly ExpenseListItemDto[];
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
}

@Injectable({ providedIn: 'root' })
export class ExpenseService {
  private readonly http = inject(HttpClient);
  private readonly tillSources = inject(TillSourceService);

  getExpenses({ search, status, page, pageSize }: ExpenseListQuery): Observable<PaginatedExpenses> {
    let params = new HttpParams()
      .set('status', status)
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());
    if (search) {
      params = params.set('search', search);
    }
    return this.http.get<PaginatedExpenses>(EXPENSE_ENDPOINTS.list, { params });
  }

  getExpenseById(expenseId: string): Observable<ExpenseDto> {
    return this.http.get<ExpenseDto>(EXPENSE_ENDPOINTS.detail(expenseId));
  }

  gstOptions(scope: ScopeOwner) {
    const request = { context: scopedRequestContext(scope) };
    return forkJoin({
      suppliers: this.http.get<readonly ExpenseGstSupplierOption[]>(SUPPLIER_ENDPOINTS.list, {
        ...request,
        params: new HttpParams().set('include_system', false),
      }).pipe(catchError(() => of([]))),
      shopState: this.http.get<{ taxProfile?: { stateCode?: string } }>(SHOP_ENDPOINTS.details(scope.shopId), request).pipe(
        map((shop) => shop.taxProfile?.stateCode ?? ''),
        catchError(() => of('')),
      ),
    });
  }

  recordExpense(request: RecordExpenseRequest): Observable<ExpenseDto> {
    return this.tillSources.post<ExpenseDto>(
      '/expenses',
      'expense-record',
      'new',
      request.operationKey ?? crypto.randomUUID(),
      request,
    );
  }

  correctExpense(expenseId: string, request: RecordExpenseRequest): Observable<ExpenseDto> {
    return this.tillSources.post<ExpenseDto>(
      `/expenses/${expenseId}/correct`,
      'expense-correction',
      expenseId,
      'correction',
      request,
    );
  }
}
