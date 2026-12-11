import { chooseAdminRecord } from '../lookups/admin-record-picker.testing';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { SessionState } from '@intelibill/api';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  type BillingMoneyReport, BillingMoneyReportApi, type MoneyReportFilter, formatPaiseText, formatUtcIn,
} from './billing-money-report-api.service';
import { BillingMoneyReportPageComponent, istWindow } from './billing-money-report-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const contract = JSON.parse(readFileSync(join(process.cwd(), '../../../tests/contracts/licensing/billing-money-report-v1.json'),
  'utf-8')) as { sample: BillingMoneyReport };
const sample = contract.sample;

afterEach(() => TestBed.resetTestingModule());

function setup(read: BillingMoneyReportApi['read'], grants: string[] = ['billing']) {
  const capabilities = signal(grants);
  const state = signal<SessionState>('authenticated');
  const sessionId = signal<string | null>('session-1');
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: { 'en-IN': en, 'hi-IN': hi },
      translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
      preloadLangs: true,
    })],
    providers: [
      provideRouter([]),
      { provide: AdminSessionService, useValue: { state, capabilities, adminId: signal('admin-1'), sessionId } },
      { provide: BillingMoneyReportApi, useValue: { read } },
    ],
  });
  const fixture = TestBed.createComponent(BillingMoneyReportPageComponent);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state, sessionId };
}

async function settle(fixture: ReturnType<typeof setup>['fixture']) {
  await fixture.whenStable();
  fixture.detectChanges();
}

const text = (el: HTMLElement, id: string) => el.querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim();

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('BillingMoneyReportPageComponent', () => {
  it('shows unavailable settlement and conditional forecast', async () => {
    const { fixture, el } = setup(vi.fn(() => of(sample)));
    await settle(fixture);
    expect(text(el, 'money-gross')).toContain('₹120.00 · 1 recorded');
    expect(text(el, 'money-net')).toContain('₹120.00');
    expect(text(el, 'money-refunds')).toContain('₹0.00');
    expect(text(el, 'money-settlement')).toContain('Unavailable — no bank settlement evidence is recorded');
    expect(text(el, 'money-uncertain')).toContain('Outcome unknown: 1 recorded · ₹45.00');
    expect(text(el, 'money-unpaid')).toContain('Payment being verified: 1 recorded · ₹120.00');
    expect(text(el, 'money-forecast')).toContain('If these open orders are paid in full: ₹120.00 · 1 recorded');
    expect(text(el, 'money-forecast')).toContain('never added to verified or net money');
    expect(el.querySelectorAll('[data-testid="money-row"]')).toHaveLength(4);
    expect(el.querySelectorAll('[data-testid="money-row-forecast"]')).toHaveLength(1);
    expect(text(el, 'money-evaluated-at')).toContain('31 Jan 2028, 04:33:00');
  });

  it('shows unavailable settlement for an empty selection too', async () => {
    const empty: BillingMoneyReport = { ...sample, items: [], summary: { ...sample.summary,
      verifiedGross: { amountPaise: '0', count: 0 }, netConfirmed: { amountPaise: '0' }, uncertainRefunds: [],
      unpaidOrders: { count: 0, amountPaise: '0', byStatus: [] }, forecast: { ...sample.summary.forecast, count: 0, amountPaise: '0' } } };
    const { fixture, el } = setup(vi.fn(() => of(empty)));
    await settle(fixture);
    expect(text(el, 'money-settlement')).toContain('Unavailable');
    expect(text(el, 'money-empty')).toBe('No recorded facts in this selection.');
  });

  it('drops stale pages after filter or grant changes', async () => {
    const late = new Subject<BillingMoneyReport>();
    const read = vi.fn((filter: MoneyReportFilter) => filter.accountId === null && read.mock.calls.length === 1 ? late : of(sample));
    const { fixture, el, capabilities } = setup(read);
    chooseAdminRecord(el, 'money-account', sample.items[0].accountId);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-apply"]')).click();
    fixture.detectChanges();
    late.next({ ...sample, summary: { ...sample.summary, verifiedGross: { amountPaise: '999900', count: 9 } } });
    await settle(fixture);
    expect(read).toHaveBeenCalledTimes(2);
    expect(read.mock.calls[1][0].accountId).toBe(sample.items[0].accountId);
    expect(text(el, 'money-gross')).toContain('₹120.00');
    capabilities.set(['support']);
    await settle(fixture);
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
    expect(text(el, 'money-denied')).toContain('Only Billing administrators');
  });

  it('appends cursor pages from a keyboard-operable button and restarts on a changed fence', async () => {
    const read = vi.fn((_: MoneyReportFilter, after: string | null) => after === null ? of({ ...sample, nextCursor: 'c1' })
      : after === 'c1' ? of({ ...sample, items: [{ ...sample.items[0], factId: 'next-page' }], nextCursor: 'c2' })
        : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup(read);
    await settle(fixture);
    const more = () => requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-more"]'));
    expect(more().tagName).toBe('BUTTON');
    more().click();
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="money-row"]')).toHaveLength(5);
    more().click();
    await settle(fixture);
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
    expect(el.querySelector('[data-testid="money-restart"]')).not.toBeNull();
  });

  it('filters the drill-down by fact kind and refuses an invalid account before reading', async () => {
    const read = vi.fn(() => of(sample));
    const { fixture, el } = setup(read);
    await settle(fixture);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-view-Refund"]')).click();
    await settle(fixture);
    const rows = el.querySelectorAll('[data-testid="money-row"]');
    expect(rows).toHaveLength(1);
    expect(rows[0].getAttribute('data-status')).toBe('Unknown');
    chooseAdminRecord(el, 'money-account', 'not-an-account');
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-apply"]')).click();
    await settle(fixture);
    expect(read).toHaveBeenCalledTimes(1);
    expect(el.querySelector('[data-testid="money-invalid"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
  });

  it('runs one continuation per cursor and drops a stale one', async () => {
    const late = new Subject<BillingMoneyReport>();
    const read = vi.fn((_: MoneyReportFilter, after: string | null) => after === null ? of({ ...sample, nextCursor: 'c1' }) : late);
    const { fixture, el } = setup(read);
    await settle(fixture);
    const more = () => requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-more"]'));
    more().click();
    more().click();
    fixture.detectChanges();
    expect(more().disabled).toBe(true);
    expect(more().getAttribute('aria-busy')).toBe('true');
    expect(text(el, 'money-more')).toBe('Loading more facts…');
    late.next({ ...sample, items: [{ ...sample.items[0], factId: 'next-page' }], nextCursor: 'c2' });
    late.complete();
    await settle(fixture);
    expect(read.mock.calls.filter(([, after]) => after === 'c1')).toHaveLength(1);
    const ids = [...el.querySelectorAll('[data-testid="money-row-fact"]')].map(node => node.textContent);
    expect(ids).toHaveLength(5);
    expect(new Set(ids).size).toBe(5);
    expect(more().disabled).toBe(false);
    expect(read).toHaveBeenCalledTimes(2);
  });

  it('distinguishes an unmatched loaded page from a selection with no matching facts', async () => {
    const receiptsOnly = { ...sample, items: sample.items.filter(item => item.factKind !== 'Refund'), nextCursor: 'c1' };
    const read = vi.fn((_: MoneyReportFilter, after: string | null) => after === null ? of(receiptsOnly)
      : of({ ...sample, items: sample.items.filter(item => item.factKind === 'Refund'), nextCursor: null }));
    const { fixture, el } = setup(read);
    await settle(fixture);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-view-Refund"]')).click();
    await settle(fixture);
    expect(text(el, 'money-partial')).toContain('No matching facts on the pages loaded so far');
    expect(el.querySelector('[data-testid="money-empty"]')).toBeNull();
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-more"]')).click();
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="money-row"]')).toHaveLength(1);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="money-view-Order"]')).click();
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="money-row"]')).toHaveLength(2);
  });

  it('shows each fact reference and its evidence basis apart from the booking time', async () => {
    const requested = { ...sample.items[2], factId: 'requested-refund', status: 'Requested', provenanceBasis: 'RequestedAmount' };
    const fallback = { ...sample.items[3], factId: 'second-receipt', provenanceBasis: 'ObservedAtVerification',
      provenanceAt: '2028-01-31T04:31:00.5+00:00' };
    const manual = { ...sample.items[3], factId: 'manual-receipt', source: 'Manual' as const, provenanceBasis: 'ManualReceived' };
    const { fixture, el } = setup(vi.fn(() => of({ ...sample, items: [...sample.items, requested, fallback, manual] })));
    await settle(fixture);
    const row = (id: string) => requiredValue([...el.querySelectorAll<HTMLElement>('[data-testid="money-row"]')]
      .find(node => node.querySelector('[data-testid="money-row-fact"]')?.textContent === id)).textContent.replace(/\s+/g, ' ');
    expect(row(sample.items[3].factId)).toContain('Verified 31 Jan 2028, 04:30:00 UTC · provider capture 31 Jan 2028, 04:30:00 UTC');
    expect(row('second-receipt')).toContain('capture time not reported; observed at verification 31 Jan 2028, 04:31:00.5 UTC');
    expect(row('manual-receipt')).toContain('received 31 Jan 2028, 04:30:00 UTC · Manual receipt');
    expect(row(sample.items[2].factId)).toContain('approved amount, decided');
    expect(row('requested-refund')).toContain('Requested by customer · ₹45.00');
    expect(row('requested-refund')).toContain('requested amount, requested');
    expect(row(sample.items[0].factId)).toContain('frozen full price, payable until 31 Jan 2028, 04:47:00 UTC');
    expect(text(el, 'money-settlement')).toContain('Unavailable');
  });

  it('labels a renewal past its grace boundary as payment window closed in summary and detail', async () => {
    const graceEnd = '2028-01-31T04:30:00+00:00';
    const closedRenewal = {
      ...sample.items[0], factId: 'grace-closed-renewal', status: 'Expired', orderKind: 'Renewal',
      provenanceAt: graceEnd, expiresAt: graceEnd, forecastEligible: false,
    };
    const report: BillingMoneyReport = {
      ...sample, evaluatedAt: graceEnd, items: [closedRenewal], nextCursor: null,
      summary: {
        ...sample.summary, verifiedGross: { amountPaise: '0', count: 0 }, netConfirmed: { amountPaise: '0' },
        uncertainRefunds: [],
        unpaidOrders: {
          count: 1,
          amountPaise: '12000',
          byStatus: [{ status: 'Expired', count: 1, amountPaise: '12000' }],
        },
        forecast: { ...sample.summary.forecast, count: 0, amountPaise: '0' },
      },
    };
    const { fixture, el } = setup(vi.fn(() => of(report)));
    await settle(fixture);
    expect(text(el, 'money-unpaid')).toContain('Payment window closed: 1 recorded · ₹120.00');
    expect(text(el, 'money-unpaid')).not.toContain('Quote expired');
    expect(text(el, 'money-forecast')).toContain('₹0.00 · 0 recorded');
    expect(text(el, 'money-row')).toContain('Unpaid order · Payment window closed · ₹120.00 INR');
    expect(text(el, 'money-row')).toContain('frozen full price, payable until 31 Jan 2028, 04:30:00 UTC');
    expect(text(el, 'money-row')).toContain('Renewal');
    expect(el.querySelectorAll('[data-testid="money-row-forecast"]')).toHaveLength(0);
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    await settle(fixture);
    expect(text(el, 'money-unpaid')).toContain('भुगतान अवधि बंद');
    expect(text(el, 'money-row')).toContain('भुगतान अवधि बंद');
    expect(text(el, 'money-row')).toContain('31 जन॰ 2028, 04:30:00 UTC');
  });

  it('switches dates and amounts to the chosen language', async () => {
    const { fixture, el } = setup(vi.fn(() => of(sample)));
    await settle(fixture);
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    await settle(fixture);
    expect(text(el, 'money-evaluated-at')).toContain('31 जन॰ 2028, 04:33:00 UTC');
    expect(text(el, 'money-gross')).toContain('₹120.00');
  });

  it('clears finance facts when the session ends', async () => {
    const { fixture, el, state } = setup(vi.fn(() => of(sample)));
    await settle(fixture);
    state.set('unauthenticated');
    await settle(fixture);
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
    expect(el.querySelector('[data-testid="money-session"]')).not.toBeNull();
  });

  it('renders clickable account, payment, invoice and refund links on money report rows', async () => {
    const { fixture, el } = setup(vi.fn(() => of(sample)));
    await settle(fixture);
    const refundRow = requiredValue(el.querySelector<HTMLElement>('[data-testid="money-row"][data-kind="Refund"]'));
    const receiptRow = requiredValue(el.querySelector<HTMLElement>('[data-testid="money-row"][data-kind="Receipt"]'));
    expect(refundRow.querySelector<HTMLAnchorElement>('[data-testid="money-row-account-action"]')?.getAttribute('href'))
      .toContain(`/accounts?account=${sample.items[2].accountId}`);
    expect(refundRow.querySelector<HTMLAnchorElement>('[data-testid="money-row-payment-action"]')?.getAttribute('href'))
      .toContain(`/payments?account=${sample.items[2].accountId}&order=${sample.items[2].orderId}`);
    expect(refundRow.querySelector<HTMLAnchorElement>('[data-testid="money-row-invoice-action"]')?.getAttribute('href'))
      .toContain(`/payments/documents?account=${sample.items[2].accountId}&order=${sample.items[2].orderId}`);
    expect(refundRow.querySelector<HTMLAnchorElement>('[data-testid="money-row-refund-action"]')?.getAttribute('href'))
      .toContain(`/payments/refunds?account=${sample.items[2].accountId}&order=${sample.items[2].orderId}`);
    expect(receiptRow.querySelector('[data-testid="money-row-refund-action"]')).toBeNull();
  });
});

describe('money report formatting and locales', () => {
  it('formats exact signed paise strings in the locale grouping without floating point', () => {
    expect(formatPaiseText('12000')).toBe('₹120.00');
    expect(formatPaiseText('-4500')).toBe('-₹45.00');
    expect(formatPaiseText('5')).toBe('₹0.05');
    expect(formatPaiseText('123456789012345678')).toBe('₹1,23,45,67,89,01,23,456.78');
    expect(formatPaiseText('-922337203685477580799', 'en-IN')).toBe('-₹92,23,37,20,36,85,47,75,807.99');
    expect(formatPaiseText('12000', 'bn-IN')).toBe(
      new Intl.NumberFormat('bn-IN', { style: 'currency', currency: 'INR' }).format(120),
    );
  });

  it('formats exact UTC instants in the locale with sub-second digits', () => {
    expect(formatUtcIn('2028-01-31T04:33:00.123456+00:00', 'en-IN')).toBe('31 Jan 2028, 04:33:00.123456 UTC');
    expect(formatUtcIn('2028-01-31T04:33:00+00:00', 'hi-IN')).toBe('31 जन॰ 2028, 04:33:00 UTC');
    expect(formatUtcIn(null)).toBeNull();
  });

  it('turns inclusive IST days into an offset-qualified half-open window', () => {
    expect(istWindow('2028-01-31', '2028-02-29')).toEqual({ from: '2028-01-31T00:00:00+05:30', to: '2028-03-01T00:00:00+05:30' });
    expect(istWindow('2028-02-02', '2028-02-01')).toBeNull();
  });

  it('ships every money report key in all nine admin locales without copied English', () => {
    const dir = join(process.cwd(), 'src/assets/i18n');
    const read = (code: string) => (JSON.parse(readFileSync(join(dir, `${code}.json`), 'utf-8')) as { moneyReport: object }).moneyReport;
    const flatten = (value: object, prefix = ''): Record<string, string> => Object.fromEntries(Object.entries(value)
      .flatMap(([key, item]) => typeof item === 'string' ? [[prefix + key, item]]
        : Object.entries(flatten(item as object, `${prefix}${key}.`))));
    const english = flatten(read('en-IN'));
    for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      const local = flatten(read(code));
      expect(Object.keys(local).sort()).toEqual(Object.keys(english).sort());
      if (code !== 'en-IN') expect(Object.keys(local).filter(key => local[key] === english[key]), code).toEqual([]);
    }
  });
});
