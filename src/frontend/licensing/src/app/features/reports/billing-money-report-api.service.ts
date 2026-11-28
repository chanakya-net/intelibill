import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

/** Exact signed paise integer as a decimal string; never parsed into a JavaScript number. */
export type PaiseText = string;

export interface MoneyStatusTotal { readonly status: string; readonly count: number; readonly amountPaise: PaiseText }

export interface MoneySummary {
  readonly verifiedGross: { readonly amountPaise: PaiseText; readonly count: number };
  readonly confirmedRefunds: { readonly amountPaise: PaiseText; readonly count: number };
  readonly netConfirmed: { readonly amountPaise: PaiseText };
  /** Always `Unavailable` in v1: gateway capture and manual receipts are not bank settlement. */
  readonly bankSettlement: { readonly status: 'Unavailable'; readonly amountPaise: null; readonly reason: string };
  readonly uncertainRefunds: readonly MoneyStatusTotal[];
  readonly unpaidOrders: { readonly count: number; readonly amountPaise: PaiseText; readonly byStatus: readonly MoneyStatusTotal[] };
  readonly forecast: { readonly basis: 'IfOpenOrdersPaidInFull'; readonly count: number; readonly amountPaise: PaiseText };
}

export type MoneyFactKind = 'Receipt' | 'Refund' | 'Order';

export interface MoneyFact {
  readonly factKind: MoneyFactKind;
  readonly factId: string;
  readonly accountId: string;
  readonly orderId: string;
  readonly eventAt: string;
  readonly status: string;
  readonly amountPaise: PaiseText;
  readonly currency: string;
  readonly source: 'Provider' | 'Manual' | null;
  readonly provenanceAt: string | null;
  readonly provenanceBasis: string | null;
  readonly orderKind: string | null;
  readonly expiresAt: string | null;
  readonly shopCount: number | null;
  readonly forecastEligible: boolean;
}

export interface BillingMoneyReport {
  readonly schemaVersion: 1;
  readonly scope: 'Provider' | 'Account';
  readonly accountId: string | null;
  readonly currency: string;
  readonly from: string;
  readonly to: string;
  readonly evaluatedAt: string;
  readonly summary: MoneySummary;
  readonly items: readonly MoneyFact[];
  readonly nextCursor: string | null;
}

export interface MoneyReportFilter {
  readonly from: string;
  readonly to: string;
  readonly currency: string;
  readonly accountId: string | null;
}

export const moneyReportCurrencies = ['INR'] as const;

/** `₹1,234.50` / `−₹45.00` from an exact paise string, without floating point. */
export function formatPaiseText(value: PaiseText): string {
  const negative = value.startsWith('-');
  const digits = (negative ? value.slice(1) : value).padStart(3, '0');
  const whole = digits.slice(0, -2).replace(/^0+(?=\d)/, '').replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  return `${negative ? '−' : ''}₹${whole}.${digits.slice(-2)}`;
}

@Injectable({ providedIn: 'root' })
export class BillingMoneyReportApi {
  private readonly http = inject(HttpClient);

  /** One page at one frozen evaluation instant; `after` continues it or answers 409 to restart. */
  read(filter: MoneyReportFilter, after: string | null): Observable<BillingMoneyReport> {
    return this.http.get<BillingMoneyReport>('/api/admin/reports/money', {
      params: {
        from: filter.from, to: filter.to, currency: filter.currency, limit: 25,
        ...(filter.accountId ? { accountId: filter.accountId } : {}), ...(after ? { after } : {}),
      },
    });
  }
}
