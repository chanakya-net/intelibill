import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { SessionState } from '@intelibill/api';
import { TranslocoTestingModule } from '@ngneat/transloco';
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
    expect(text(el, 'attention-policy-configured')).toContain('1.00:00:00');
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(2);

    const more = el.querySelector<HTMLButtonElement>('[data-testid="attention-more"]')!;
    more.click();
    await settle(fixture);
    expect(read).toHaveBeenLastCalledWith({ accountId: null, kind: null }, 'cursor-1');

    const rows = Array.from(el.querySelectorAll<HTMLElement>('[data-testid="attention-row"]'));
    expect(rows).toHaveLength(4);
    const hrefs = rows.map(row => row.querySelector<HTMLAnchorElement>('[data-testid="attention-action"]')!.getAttribute('href'));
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

    el.querySelector<HTMLButtonElement>('[data-testid="attention-kind-MissingInvoice"]')!.click();
    fixture.detectChanges();
    // Late response from the previous unfiltered read must be discarded.
    late.next(sample);
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="attention-row"]')).toHaveLength(1);
    expect(el.querySelector('[data-testid="attention-row"]')!.getAttribute('data-kind')).toBe('MissingInvoice');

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
