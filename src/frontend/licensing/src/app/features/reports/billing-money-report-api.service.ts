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

/**
 * An exact signed paise string as INR in the locale's own currency format and digit grouping (`₹1,23,456.78` in
 * en-IN). The decimal rupee string goes to `Intl.NumberFormat` as an exact numeric literal, never a JavaScript number.
 */
export function formatPaiseText(value: PaiseText, locale = 'en-IN'): string {
  const negative = value.startsWith('-');
  const digits = (negative ? value.slice(1) : value).padStart(3, '0');
  const rupees = `${negative ? '-' : ''}${digits.slice(0, -2).replace(/^0+(?=\d)/, '')}.${digits.slice(-2)}`;
  // ES2023 Intl accepts a decimal string and formats it exactly; the ES2022 typings only name `number`.
  return new Intl.NumberFormat(locale, { style: 'currency', currency: 'INR' }).format(rupees as unknown as number);
}

/** An exact UTC instant in the locale's date words, keeping the server's sub-second digits and an explicit `UTC`. */
export function formatUtcIn(value: string | null, locale = 'en-IN'): string | null {
  const parsed = value === null ? null : new Date(value);
  if (value === null || parsed === null || Number.isNaN(parsed.getTime())) return null;
  const fraction = /T\d{2}:\d{2}:\d{2}\.(\d+)/.exec(value)?.[1]?.replace(/0+$/, '') ?? '';
  const parts = new Intl.DateTimeFormat(locale, {
    timeZone: 'UTC', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(parsed);
  const text = parts.map(part => part.type === 'second' && fraction ? `${part.value}.${fraction}` : part.value).join('');
  return `${text} UTC`;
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
