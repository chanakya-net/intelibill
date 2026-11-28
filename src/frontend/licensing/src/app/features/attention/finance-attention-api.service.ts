import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

export type FinanceAttentionKind = 'UnknownCapture' | 'UnmatchedMoney' | 'RefundAttention' | 'MissingInvoice';

export type FinanceAttentionActionKind =
  | 'InspectPayment'
  | 'ReviewUnmatchedMoney'
  | 'ReconcileRefund'
  | 'UploadAccountingInvoice';

export type InvoiceIssuancePolicyStatus = 'Configured' | 'NotConfigured' | 'Invalid';

export interface InvoiceIssuancePolicy {
  readonly status: InvoiceIssuancePolicyStatus;
  readonly targetDuration: string | null;
}

export interface FinanceAttentionCounts {
  readonly total: number;
  readonly unknownCapture: number;
  readonly unmatchedMoney: number;
  readonly refundAttention: number;
  readonly missingInvoice: number;
}

export interface FinanceAttentionAction {
  readonly kind: FinanceAttentionActionKind;
  readonly accountId: string;
  readonly orderId: string | null;
  readonly caseId: string | null;
  readonly refundRequestId: string | null;
}

export interface FinanceAttentionItem {
  readonly itemKind: FinanceAttentionKind;
  readonly itemId: string;
  readonly accountId: string;
  readonly orderId: string;
  readonly attemptId: string | null;
  readonly caseId: string | null;
  readonly refundRequestId: string | null;
  readonly sourceAt: string;
  readonly dueAt: string | null;
  readonly status: string;
  readonly detail: string | null;
  readonly amountPaise: string;
  readonly currency: string;
  readonly action: FinanceAttentionAction;
}

export interface FinanceAttentionResponse {
  readonly schemaVersion: 1;
  readonly scope: 'Provider' | 'Account';
  readonly accountId: string | null;
  readonly kind: FinanceAttentionKind | null;
  readonly evaluatedAt: string;
  readonly invoiceIssuancePolicy: InvoiceIssuancePolicy;
  readonly counts: FinanceAttentionCounts;
  readonly items: readonly FinanceAttentionItem[];
  readonly nextCursor: string | null;
}

export interface FinanceAttentionFilter {
  readonly accountId: string | null;
  readonly kind: FinanceAttentionKind | null;
}

export interface ResolutionRouteTarget {
  readonly commands: readonly string[];
  readonly queryParams?: Readonly<Record<string, string>>;
}

export const financeAttentionKinds: readonly FinanceAttentionKind[] = [
  'UnknownCapture',
  'UnmatchedMoney',
  'RefundAttention',
  'MissingInvoice',
];

/**
 * Maps a typed backend action reference to its existing authorized admin route without duplicating mutation logic
 * or accepting raw URLs from the server.
 */
export function resolutionLink(action: FinanceAttentionAction): ResolutionRouteTarget {
  switch (action.kind) {
    case 'InspectPayment':
      return {
        commands: ['/payments'],
        queryParams: { account: action.accountId, order: action.orderId ?? '' },
      };
    case 'ReviewUnmatchedMoney':
      return {
        commands: ['/payments/review'],
        queryParams: { account: action.accountId, case: action.caseId ?? '' },
      };
    case 'ReconcileRefund':
      return {
        commands: ['/payments/refunds', action.accountId, action.refundRequestId ?? '', 'approve'],
      };
    case 'UploadAccountingInvoice':
      return {
        commands: ['/payments/documents'],
        queryParams: { account: action.accountId, order: action.orderId ?? '' },
      };
  }
}

@Injectable({ providedIn: 'root' })
export class FinanceAttentionApi {
  private readonly http = inject(HttpClient);

  /** Read-only paged snapshot of unresolved finance attention items. */
  read(filter: FinanceAttentionFilter, after: string | null): Observable<FinanceAttentionResponse> {
    const params: Record<string, string | number> = { limit: 25 };
    if (filter.accountId) {
      params['accountId'] = filter.accountId;
    }

    if (filter.kind) {
      params['kind'] = filter.kind;
    }

    if (after) {
      params['after'] = after;
    }

    return this.http.get<FinanceAttentionResponse>('/api/admin/attention/finance', { params });
  }
}
