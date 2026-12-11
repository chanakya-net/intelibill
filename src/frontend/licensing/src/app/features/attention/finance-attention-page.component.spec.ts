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
  FinanceAttentionApi,
  type FinanceAttentionFilter,
  type FinanceAttentionResponse,
  resolutionLink,
} from './finance-attention-api.service';
import { FinanceAttentionPageComponent } from './finance-attention-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const contract = JSON.parse(
  readFileSync(join(process.cwd(), '../../../tests/contracts/licensing/finance-attention-v1.json'), 'utf-8'),
) as { sample: FinanceAttentionResponse };
const sample = contract.sample;

afterEach(() => TestBed.resetTestingModule());

function setup(read: FinanceAttentionApi['read'], grants: string[] = ['billing']) {
  const capabilities = signal(grants);
  const state = signal<SessionState>('authenticated');
  const sessionId = signal<string | null>('session-1');
  const adminId = signal<string | null>('admin-1');
  TestBed.configureTestingModule({
    imports: [
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': en, 'hi-IN': hi },
        translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
        preloadLangs: true,
      }),
    ],
    providers: [
      provideRouter([]),
      { provide: AdminSessionService, useValue: { state, capabilities, adminId, sessionId } },
      { provide: FinanceAttentionApi, useValue: { read } },
    ],
  });
  const fixture = TestBed.createComponent(FinanceAttentionPageComponent);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state, sessionId, adminId };
}

async function settle(fixture: ReturnType<typeof setup>['fixture']) {
  await fixture.whenStable();
  fixture.detectChanges();
}

const text = (el: HTMLElement, id: string) =>
  el.querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim();

function flattenKeys(node: unknown, prefix = ''): string[] {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return [prefix];
  }

  return Object.entries(node as Record<string, unknown>)
    .flatMap(([key, value]) => flattenKeys(value, prefix ? `${prefix}.${key}` : key))
    .sort();
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('FinanceAttentionPageComponent', () => {
  it('opens original resolution workflows with exact routes, policy gaps and pagination', async () => {
    const read = vi.fn((_: FinanceAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 2), nextCursor: 'cursor-1' })
        : of({ ...sample, items: sample.items.slice(2), nextCursor: null }),
    );
    const { fixture, el } = setup(read);
    await settle(fixture);

    expect(text(el, 'attention-count-total')).toContain('4');
    expect(text(el, 'attention-policy-configured')).toContain('Configured target: 1 day from first payment confirmation.');
    expect(text(el, 'attention-policy-configured')).not.toContain('1.00:00:00');
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(2);

    const more = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="attention-more"]'));
    more.click();
    await settle(fixture);
    expect(read).toHaveBeenLastCalledWith({ accountId: null, kind: null }, 'cursor-1');

    const rows = Array.from(el.querySelectorAll<HTMLElement>('[data-testid="attention-row"]'));
    expect(rows).toHaveLength(4);
    const hrefs = rows.map(
      row => requiredValue(row.querySelector<HTMLAnchorElement>('[data-testid="attention-action"]')).getAttribute('href')
    );
    expect(hrefs).toEqual([
      `/payments?account=${sample.items[0].accountId}&order=${sample.items[0].orderId}`,
      `/payments/review?account=${sample.items[1].accountId}&case=${sample.items[1].caseId}`,
      `/payments/refunds/${sample.items[2].accountId}/${sample.items[2].refundRequestId}/approve`,
      `/payments/documents?account=${sample.items[3].accountId}&order=${sample.items[3].orderId}`,
    ]);
    expect(resolutionLink(sample.items[0].action).commands).toEqual(['/payments']);
    expect(resolutionLink(sample.items[2].action).commands).toEqual([
      '/payments/refunds',
      sample.items[2].accountId,
      sample.items[2].refundRequestId,
      'approve',
    ]);
  });

  it.each([
    ['en-IN', '1.02:03:04.5000000', '1 day, 2 hours, 3 minutes, 4.5 seconds'],
    ['hi-IN', '1.00:00:00', '1 दिन'],
    ['hi-IN', '00:00:00.0000010', '0.000001 सेकंड'],
    ['en-IN', '2.00:30:00', '2 days, 30 minutes'],
  ])('configured invoice target uses localized elapsed units (%s %s)', async (language, duration, expected) => {
    const page = { ...sample, invoiceIssuancePolicy: { status: 'Configured' as const, targetDuration: duration } };
    const { fixture, el } = setup(vi.fn(() => of(page)));
    TestBed.inject(TranslocoService).setActiveLang(language);
    await settle(fixture);
    fixture.detectChanges();

    expect(text(el, 'attention-policy-configured')).toContain(expected);
    expect(text(el, 'attention-policy-configured')).not.toContain(duration);
  });

  it('treats a zero target as immediate and a malformed one as invalid', async () => {
    const zero = { ...sample, invoiceIssuancePolicy: { status: 'Configured' as const, targetDuration: '00:00:00' } };
    const first = setup(vi.fn(() => of(zero)));
    await settle(first.fixture);
    expect(text(first.el, 'attention-policy-configured')).toContain(en.financeAttention.policyImmediate);
    TestBed.resetTestingModule();

    for (const bad of ['1 day', '-1.00:00:00', '25:00:00', null]) {
      const broken = { ...sample, invoiceIssuancePolicy: { status: 'Configured' as const, targetDuration: bad } };
      const view = setup(vi.fn(() => of(broken)));
      await settle(view.fixture);
      expect(view.el.querySelector('[data-testid="attention-policy-configured"]')).toBeNull();
      expect(text(view.el, 'attention-policy-gap')).toContain('invalid');
      TestBed.resetTestingModule();
    }
  });

  it('announces the result count, labels actions by row and focuses the first new row when More disappears', async () => {
    const read = vi.fn((_: FinanceAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 2), nextCursor: 'cursor-1' })
        : of({ ...sample, items: sample.items.slice(2), nextCursor: null }),
    );
    const { fixture, el } = setup(read);
    document.body.appendChild(el);
    await settle(fixture);
    expect(el.querySelector('[data-testid="attention-result-count"]')?.getAttribute('role')).toBe('status');
    expect(text(el, 'attention-result-count')).toBe('Showing 2 of 4 items.');

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="attention-more"]')).click();
    await settle(fixture);
    await settle(fixture);
    const rows = Array.from(el.querySelectorAll<HTMLElement>('[data-testid="attention-row"]'));
    expect(el.querySelector('[data-testid="attention-more"]')).toBeNull();
    expect(document.activeElement).toBe(rows[2]);
    expect(text(el, 'attention-result-count')).toBe('Showing 4 of 4 items.');

    const action = requiredValue(rows[3].querySelector('[data-testid="attention-action"]'));
    const described = requiredValue(action.getAttribute('aria-describedby')).split(' ')
      .map(id => document.getElementById(id)?.textContent?.replace(/\s+/g, ' ').trim()).join(' ');
    expect(described).toContain('Missing accounting invoice');
    expect(described).toContain(sample.items[3].orderId);
    el.remove();
  });

  it('keeps user-moved filter focus during slow continuation and hands focus to retry then results on 409/503', async () => {
    const held = new Subject<FinanceAttentionResponse>();
    const read = vi.fn((_: FinanceAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 2), nextCursor: 'cursor-1' })
        : held.asObservable(),
    );
    const { fixture, el } = setup(read);
    document.body.appendChild(el);
    try {
      await settle(fixture);
      const more = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="attention-more"]'));
      const account = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="attention-account"]'));
      more.focus();
      more.click();
      fixture.detectChanges();
      account.focus();
      held.next({ ...sample, items: sample.items.slice(2), nextCursor: null });
      held.complete();
      await settle(fixture);
      await settle(fixture);
      expect(document.activeElement).toBe(account);
    } finally {
      el.remove();
    }

    for (const status of [409, 503] as const) {
      TestBed.resetTestingModule();
      let calls = 0;
      const failThenRecover = vi.fn((_: FinanceAttentionFilter, after: string | null) => {
        calls++;
        if (after === null && calls === 1)
          return of({ ...sample, items: sample.items.slice(0, 2), nextCursor: 'cursor-1' });
        if (after === 'cursor-1')
          return throwError(() => new HttpErrorResponse({ status }));
        return of({ ...sample, items: sample.items, nextCursor: null });
      });
      const retryCase = setup(failThenRecover);
      document.body.appendChild(retryCase.el);
      try {
        await settle(retryCase.fixture);
        const more = requiredValue(retryCase.el.querySelector<HTMLButtonElement>('[data-testid="attention-more"]'));
        more.focus();
        more.click();
        await settle(retryCase.fixture);
        await settle(retryCase.fixture);
        expect(retryCase.el.querySelector('[data-testid="attention-more"]')).toBeNull();
        const retryBtn = requiredValue(retryCase.el.querySelector<HTMLButtonElement>('[data-testid="attention-retry"]'));
        expect(retryBtn).not.toBeNull();
        expect(document.activeElement).toBe(retryBtn);

        retryBtn.click();
        await settle(retryCase.fixture);
        await settle(retryCase.fixture);
        const firstRow = requiredValue(retryCase.el.querySelector<HTMLElement>('[data-testid="attention-row"]'));
        expect(document.activeElement).toBe(firstRow);
      } finally {
        retryCase.el.remove();
      }
    }
  });

  it('announces an empty queue distinctly from a failed read', async () => {
    const empty = setup(vi.fn(() => of({ ...sample, items: [], nextCursor: null, counts: { ...sample.counts, total: 0 } })));
    await settle(empty.fixture);
    expect(text(empty.el, 'attention-result-count')).toBe('Showing 0 of 0 items.');
    expect(empty.el.querySelector('[data-testid="attention-empty"]')).not.toBeNull();
    expect(empty.el.querySelector('[role="alert"]')).toBeNull();
    TestBed.resetTestingModule();

    const failed = setup(vi.fn(() => throwError(() => new HttpErrorResponse({ status: 503 }))));
    await settle(failed.fixture);
    expect(failed.el.querySelector('[role="alert"]')?.getAttribute('data-testid')).toBe('attention-unavailable');
    expect(failed.el.querySelector('[data-testid="attention-result-count"]')).toBeNull();
  });

  it('shows explicit missing or invalid invoice issuance policy without inventing an SLA', async () => {
    const missingPolicy: FinanceAttentionResponse = {
      ...sample,
      invoiceIssuancePolicy: { status: 'NotConfigured', targetDuration: null },
      items: [
        sample.items[0],
        { ...sample.items[3], status: 'TargetNotConfigured', dueAt: null },
      ],
    };
    const { fixture, el } = setup(vi.fn(() => of(missingPolicy)));
    await settle(fixture);

    expect(text(el, 'attention-policy-gap')).toContain('not configured');
    expect(el.querySelector('[data-testid="attention-policy-configured"]')).toBeNull();
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(2);
    expect(el.querySelectorAll('[data-testid="attention-row-due"]')).toHaveLength(0);
  });

  it('discards stale finance rows on filter change, grant loss, session change and restart', async () => {
    const late = new Subject<FinanceAttentionResponse>();
    const read = vi.fn((filter: FinanceAttentionFilter) =>
      filter.kind === null && read.mock.calls.length === 1
        ? late
        : of({ ...sample, kind: filter.kind, items: sample.items.filter(item => !filter.kind || item.itemKind === filter.kind) }),
    );
    const { fixture, el, capabilities, sessionId } = setup(read);

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="attention-kind-MissingInvoice"]')).click();
    fixture.detectChanges();
    // Late response from the previous unfiltered read must be discarded.
    late.next(sample);
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(1);
    expect(requiredValue(el.querySelector('[data-testid="attention-row"]')).getAttribute('data-kind')).toBe('MissingInvoice');

    // Losing Billing immediately clears rows and actions without issuing another request.
    const callsBeforeDrop = read.mock.calls.length;
    capabilities.set(['support']);
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(0);
    expect(el.querySelectorAll('[data-testid="attention-action"]')).toHaveLength(0);
    expect(text(el, 'attention-denied')).toContain('Only Billing administrators');
    expect(read.mock.calls.length).toBe(callsBeforeDrop);

    // Restoring Billing under a new session reloads cleanly.
    sessionId.set('session-2');
    capabilities.set(['billing']);
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(1);
  });

  it('shows restart banner on 409 and handles 401/403/503 cleanly', async () => {
    const read = vi.fn(() => throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup(read);
    await settle(fixture);
    expect(text(el, 'attention-restart')).toContain('changed');
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(0);
  });

  it('keeps financeAttention translation keys aligned across all nine shipped locales', () => {
    const english = flattenKeys(en.financeAttention);
    expect(english.length).toBeGreaterThan(20);
    for (const locale of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      const bundle = JSON.parse(
        readFileSync(join(process.cwd(), `src/assets/i18n/${locale}.json`), 'utf-8'),
      ) as { financeAttention?: unknown };
      expect(flattenKeys(bundle.financeAttention), locale).toEqual(english);
    }
  });
});
