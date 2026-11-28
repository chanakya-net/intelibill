import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SessionState } from '@intelibill/api';
import { TranslocoTestingModule } from '@ngneat/transloco';
import { Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import { AdminSessionService } from '../auth/admin-session.service';
import { type BillingMoneyReport, BillingMoneyReportApi, type MoneyReportFilter, formatPaiseText } from './billing-money-report-api.service';
import { BillingMoneyReportPageComponent, istWindow } from './billing-money-report-page.component';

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
    const account = el.querySelector<HTMLInputElement>('[data-testid="money-account"]')!;
    account.value = sample.items[0].accountId;
    account.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>('[data-testid="money-apply"]')!.click();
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
    const more = () => el.querySelector<HTMLButtonElement>('[data-testid="money-more"]')!;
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
    el.querySelector<HTMLButtonElement>('[data-testid="money-view-Refund"]')!.click();
    await settle(fixture);
    const rows = el.querySelectorAll('[data-testid="money-row"]');
    expect(rows).toHaveLength(1);
    expect(rows[0].getAttribute('data-status')).toBe('Unknown');
    const account = el.querySelector<HTMLInputElement>('[data-testid="money-account"]')!;
    account.value = 'not-an-account';
    account.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>('[data-testid="money-apply"]')!.click();
    await settle(fixture);
    expect(read).toHaveBeenCalledTimes(1);
    expect(el.querySelector('[data-testid="money-invalid"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
  });

  it('clears finance facts when the session ends', async () => {
    const { fixture, el, state } = setup(vi.fn(() => of(sample)));
    await settle(fixture);
    state.set('unauthenticated');
    await settle(fixture);
    expect(el.querySelector('[data-testid="money-summary"]')).toBeNull();
    expect(el.querySelector('[data-testid="money-session"]')).not.toBeNull();
  });
});

describe('money report formatting and locales', () => {
  it('formats exact signed paise strings without floating point', () => {
    expect(formatPaiseText('12000')).toBe('₹120.00');
    expect(formatPaiseText('-4500')).toBe('−₹45.00');
    expect(formatPaiseText('5')).toBe('₹0.05');
    expect(formatPaiseText('123456789012345678')).toBe('₹1,234,567,890,123,456.78');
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
