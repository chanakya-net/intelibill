import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import type { SessionState } from '@intelibill/api';
import { TranslocoTestingModule } from '@ngneat/transloco';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import { type AccessOverview, AccessReportingApi, type AccountTimeline, type TimelineItem } from './access-reporting-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { AccountTimelinePageComponent, paymentLink, refundLink, workflowLinks } from './account-timeline-page.component';

const accountA = '33333333-3333-4333-8333-333333333333';
const accountB = '55555555-5555-4555-8555-555555555555';
const shop = '66666666-6666-4666-8666-666666666666';

function overview(account: string, partitions: AccessOverview['partitions'], name = 'North Shop'): AccessOverview {
  return {
    accountId: account, shopId: null, evaluatedAt: '2027-02-28T18:29:59.999999Z', partitions, nextCursor: null,
    account: { blocked: false, ...(partitions.includes('Restrictions') ? { restrictions: [] } : {}) },
    items: [{
      shopId: shop, shopName: name, trading: 'Allowed', blockedBy: [],
      ...(partitions.includes('Access') ? { access: {
        state: 'Active', basis: 'Paid', evidenceState: 'Complete', termId: 't', timeZone: 'Asia/Kolkata',
        startsAt: '2027-01-31T18:30:00Z', paidThrough: '2027-02-28T18:30:00Z', graceEndsAt: '2027-03-07T18:30:00Z',
        accessEndsAt: '2027-03-07T18:30:00Z', graceBoundary: 'Computed',
        revision: { source: 'paid', termId: 't' },
        nextChange: { at: '2027-02-28T18:30:00Z', causes: ['PaidThroughEnds'], stateAfter: 'Grace', basisAfter: 'Paid' },
        ...(partitions.includes('Commercial') ? { commercial: { pricePaise: 149900, currency: 'INR' } } : {}),
      } } : {}),
      ...(partitions.includes('Propagation') ? { propagation: {
        state: 'Pending', delivery: 'AwaitingAcknowledgement', desiredAccountRevision: 3, desiredShopRevision: 4,
        sourceVerifiedAt: '2027-02-28T10:00:00.123456Z', acknowledgedAccountRevision: 2, acknowledgedShopRevision: 4,
        merchantAppliedAt: '2027-02-27T10:00:00Z', attention: null,
      } } : {}),
      ...(partitions.includes('Devices') ? { devices: {
        devices: 1, outstandingPermits: 1, knownPermitEnd: '2027-03-01T10:00:00Z', lastContactAt: '2027-02-27T10:00:00Z',
        lastSynchronizedAt: null, lastPermitIssuedAt: '2027-02-27T10:00:00Z', disconnectedQueues: 'Unknown',
      } } : {}),
    }],
  };
}

function row(id: string, orderId: string | null = null): TimelineItem {
  return {
    family: 'Commercial', kind: 'PaidTermRecorded', sourceId: id, recordedAt: '2027-02-01T00:00:00.000123Z',
    effectiveAt: null, endsAt: null, previousEndsAt: null, scope: 'Shop', shopIds: [shop], revisionSource: 'term-id', revision: null,
    ...(orderId ? { commercial: { orderId, refundRequestId: null } } : {}),
  };
}

function page(items: TimelineItem[], nextCursor: string | null = null): AccountTimeline {
  return { accountId: accountA, evaluatedAt: '2027-02-28T00:00:00Z', partitions: ['Access'], items, nextCursor };
}

function setup(api: Partial<AccessReportingApi>, grants: string[] = ['support'], account = accountA) {
  const capabilities = signal(grants);
  const state = signal<SessionState>('authenticated');
  const adminId = signal<string | null>('admin-1');
  const sessionId = signal<string | null>('session-1');
  const params = new BehaviorSubject(convertToParamMap({ accountId: account }));
  const query = new BehaviorSubject(convertToParamMap({}));
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: { 'en-IN': en, 'hi-IN': hi },
      translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
      preloadLangs: true,
    })],
    providers: [
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { paramMap: params, queryParamMap: query } },
      { provide: AdminSessionService, useValue: { state, capabilities, adminId, sessionId } },
      { provide: AccessReportingApi, useValue: api },
    ],
  });
  const fixture = TestBed.createComponent(AccountTimelinePageComponent);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state, adminId, sessionId, params, query };
}

afterEach(() => TestBed.resetTestingModule());

describe('AccountTimelinePageComponent', () => {
  it('renders only the sections the server authorised, with labelled exact source times', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Access', 'Restrictions', 'Closures', 'Devices', 'Propagation']))),
      timeline: vi.fn(() => of(page([row('a')]))),
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="overview-evaluated-at"]')?.textContent).toContain('28 Feb 2027, 18:29:59.999999 UTC');
    expect(el.querySelector('[data-testid="access-next-change"]')?.textContent).toContain('PaidThroughEnds');
    expect(el.querySelector('[data-testid="propagation-acknowledged"]')?.textContent?.trim()).toBe('2/4');
    expect(el.querySelector('[data-testid="devices-outstanding"]')?.textContent?.trim()).toBe('1');
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(1);
    expect(el.querySelector('[data-testid="workflow-restrictions"]')?.getAttribute('href'))
      .toBe(`/restrictions?account=${accountA}`);
  });

  it('omits commercial and device sections a narrower grant did not receive', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Restrictions', 'Devices', 'Propagation']))),
      timeline: vi.fn(() => of(page([]))),
    }, ['security-administrator']);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="shop-access"]')).toBeNull();
    expect(el.querySelector('[data-testid="shop-devices"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="workflow-payment"]')).toBeNull();
    expect(el.textContent).toContain('No recorded evidence for this scope yet.');
  });

  it('drops a late answer for an earlier account after A to B to A', async () => {
    const late = new Subject<AccessOverview>();
    const overviewRead = vi.fn((account: string) => account === accountA && overviewRead.mock.calls.length === 1
      ? late : of(overview(account, ['Access'], account === accountB ? 'B Shop' : 'A Shop')));
    const { fixture, el, params } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    params.next(convertToParamMap({ accountId: accountB }));
    fixture.detectChanges();
    params.next(convertToParamMap({ accountId: accountA }));
    fixture.detectChanges();
    late.next(overview(accountA, ['Access'], 'Stale Shop'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.textContent).toContain('A Shop');
    expect(el.textContent).not.toContain('Stale Shop');
  });

  it('clears every section when the live grant is withdrawn', async () => {
    const { fixture, el, capabilities } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Access']))), timeline: vi.fn(() => of(page([row('a')]))),
    });
    await fixture.whenStable();
    fixture.detectChanges();
    capabilities.set(['platform-owner']);
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="access-overview"]')).toBeNull();
    expect(el.querySelector('[data-testid="timeline-denied"]')).not.toBeNull();
  });

  it('appends fenced pages from a keyboard-operable button and asks for an explicit restart on conflict', async () => {
    const timeline = vi.fn((_: string, __: string | null, after: string | null) => after === null
      ? of(page([row('a')], 'cursor-1'))
      : after === 'cursor-1' ? of(page([row('b')], 'cursor-2'))
        : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup({ overview: vi.fn(() => of(overview(accountA, ['Access']))), timeline });
    await fixture.whenStable();
    fixture.detectChanges();
    const more = () => el.querySelector<HTMLButtonElement>('[data-testid="timeline-more"]')!;
    expect(more().tagName).toBe('BUTTON');
    more().click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(2);
    more().click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="timeline-restart"]')?.textContent).toContain('Start again from the first page.');
  });

  it('shows unavailable with retry rather than an expiry', async () => {
    const overviewRead = vi.fn(() => throwError(() => new HttpErrorResponse({ status: 503 })));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="timeline-unavailable"]')?.textContent).toContain('This is not an expiry.');
    el.querySelector<HTMLButtonElement>('[data-testid="timeline-unavailable"] button')!.click();
    expect(overviewRead).toHaveBeenCalledTimes(2);
  });

  it('switches locale without reloading evidence', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await fixture.whenStable();
    fixture.detectChanges();
    const select = el.querySelector<HTMLSelectElement>('[data-testid="account-timeline-locale"]')!;
    select.value = 'hi-IN';
    select.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('h1')?.textContent).toContain('खाता पहुँच समयरेखा');
    expect(overviewRead).toHaveBeenCalledTimes(1);
  });

  it('links only existing permission-checked workflows for the live grant', () => {
    const view = overview(accountA, ['Access', 'Commercial', 'Closures', 'Propagation']);
    expect(workflowLinks(view, ['billing'], accountA, null).map(link => link.key)).toEqual(['status']);
    expect(workflowLinks(view, ['licensing-manager'], accountA, null).map(link => link.key)).toEqual(['reopening', 'status']);
    expect(workflowLinks(overview(accountA, ['Restrictions']), ['security-administrator'], accountA, shop)[0])
      .toEqual({ key: 'restrictions', path: '/restrictions', query: { account: accountA, shop } });
    expect(paymentLink(row('a', 'order-1'), ['billing'], accountA)?.query).toEqual({ account: accountA, order: 'order-1' });
    expect(paymentLink(row('a', 'order-1'), ['support'], accountA)).toBeNull();
    const refund = { ...row('r'), kind: 'RefundAccessDecided', commercial: { orderId: null, refundRequestId: 'request-1' } };
    expect(refundLink(refund, ['billing'], accountA)?.path).toBe(`/payments/refunds/${accountA}/request-1/approve`);
    expect(refundLink(refund, ['licensing-manager'], accountA)).toBeNull();
  });

  it('ships every reporting key in all nine admin locales without copied English', () => {
    const dir = join(process.cwd(), 'src/assets/i18n');
    const read = (code: string) => (JSON.parse(readFileSync(join(dir, `${code}.json`), 'utf-8')) as { reporting: object }).reporting;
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

async function settle(fixture: ReturnType<typeof setup>['fixture']) {
  await fixture.whenStable();
  fixture.detectChanges();
}

const testId = (el: HTMLElement, id: string) => el.querySelector(`[data-testid="${id}"]`);

describe('AccountTimelinePageComponent operator facts and lifetime', () => {
  it('renders price, evidence, revision, basis after the change, account closure and row detail for a commercial grant', async () => {
    const view = { ...overview(accountA, ['Access', 'Commercial', 'Closures', 'Propagation']),
      account: { blocked: false, closedAt: '2027-02-20T10:00:00.000123Z' } };
    const refund = { ...row('r'), kind: 'RefundAccessDecided', mode: 'EndAt', endsAt: '2027-02-25T10:00:00Z',
      previousEndsAt: '2027-03-07T18:30:00Z', commercial: { orderId: null, refundRequestId: 'request-1' } };
    const { fixture, el } = setup({ overview: vi.fn(() => of(view)), timeline: vi.fn(() => of(page([refund]))) }, ['billing']);
    await settle(fixture);
    expect(testId(el, 'access-price')?.textContent).toContain('₹1,499.00');
    expect(testId(el, 'access-evidence')?.textContent).toContain('Complete');
    expect(testId(el, 'access-revision')?.textContent).toContain('paid t');
    expect(testId(el, 'access-next-change')?.textContent).toContain('Grace / Paid');
    expect(testId(el, 'account-closed-at')?.textContent).toContain('20 Feb 2027, 10:00:00.000123 UTC');
    expect(testId(el, 'timeline-ends')?.textContent).toContain('25 Feb 2027');
    expect(testId(el, 'timeline-previous-ends')?.textContent).toContain('7 Mar 2027');
    expect(el.querySelector('[data-testid="timeline-row"]')?.textContent).toContain('EndAt');
    expect(testId(el, 'workflow-refund')?.getAttribute('href')).toBe(`/payments/refunds/${accountA}/request-1/approve`);
  });

  it('says Unknown, not Allowed, when the grant cannot see the agreement and nothing visible blocks trading', async () => {
    const view = overview(accountA, ['Restrictions', 'Devices', 'Propagation']);
    const unknown = { ...view, items: [{ ...view.items[0], trading: 'Unknown' as const }] };
    const { fixture, el } = setup({ overview: vi.fn(() => of(unknown)), timeline: vi.fn(() => of(page([]))) },
      ['security-administrator']);
    await settle(fixture);
    expect(testId(el, 'shop-trading-state')?.textContent).toContain('Not shown for your grant');
    expect(testId(el, 'shop-trading')?.textContent?.replace(/\s+/g, ' ')).toContain('Trading: Not shown for your grant');
    expect(testId(el, 'access-price')).toBeNull();
  });

  it('shows the session banner, not a denial, when the provider session is not authenticated', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const { fixture, el, state } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await settle(fixture);
    state.set('unauthenticated');
    fixture.detectChanges();
    expect(el.textContent).toContain('Your provider session ended. Sign in again.');
    expect(testId(el, 'timeline-denied')).toBeNull();
    expect(testId(el, 'access-overview')).toBeNull();
  });

  it('reloads and clears both sections when the admin session changes', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const { fixture, el, sessionId } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([row('a')]))) });
    await settle(fixture);
    sessionId.set('session-2');
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(0);
    await settle(fixture);
    expect(overviewRead).toHaveBeenCalledTimes(2);
  });

  it('keeps the history loading, not empty, while the first timeline page is in flight', async () => {
    const first = new Subject<AccountTimeline>();
    const { fixture, el } = setup({ overview: vi.fn(() => of(overview(accountA, ['Access']))), timeline: vi.fn(() => first) });
    // The timeline read stays pending, so wait on a macrotask rather than on stability.
    await new Promise(resolve => setTimeout(resolve, 0));
    fixture.detectChanges();
    expect(testId(el, 'account-history')).not.toBeNull();
    expect(el.textContent).not.toContain('No recorded evidence for this scope yet.');
    first.next(page([]));
    first.complete();
    await settle(fixture);
    expect(el.textContent).toContain('No recorded evidence for this scope yet.');
  });

  it('shows a retryable missing banner when the scoped history is not found', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Access']))),
      timeline: vi.fn(() => throwError(() => new HttpErrorResponse({ status: 404 }))),
    });
    await settle(fixture);
    expect(testId(el, 'timeline-missing')?.textContent).toContain('No access reporting exists');
    expect(testId(el, 'timeline-missing')?.querySelector('button')).not.toBeNull();
  });

  it('drops the continuation and every section when a later timeline page answers 401', async () => {
    const timeline = vi.fn((_: string, __: string | null, after: string | null) => after === null
      ? of(page([row('a')], 'cursor-1')) : throwError(() => new HttpErrorResponse({ status: 401 })));
    const { fixture, el } = setup({ overview: vi.fn(() => of(overview(accountA, ['Access']))), timeline });
    await settle(fixture);
    el.querySelector<HTMLButtonElement>('[data-testid="timeline-more"]')!.click();
    await settle(fixture);
    expect(testId(el, 'timeline-more')).toBeNull();
    expect(testId(el, 'access-overview')).toBeNull();
    expect(el.textContent).toContain('Your provider session ended. Sign in again.');
  });

  it('replaces the visible shops page by page and restarts from the first page when the roster changed', async () => {
    const second = { ...overview(accountA, ['Access'], 'South Shop'), evaluatedAt: '2027-02-28T18:30:00.5Z' };
    const overviewRead = vi.fn((_: string, __: string | null, after: string | null = null) => after === null
      ? of({ ...overview(accountA, ['Access'], 'North Shop'), nextCursor: 'shops-1' })
      : after === 'shops-1' ? of(second) : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await settle(fixture);
    const next = el.querySelector<HTMLButtonElement>('[data-testid="overview-next"]')!;
    expect(next.tagName).toBe('BUTTON');
    next.click();
    await settle(fixture);
    expect(el.textContent).toContain('South Shop');
    expect(el.textContent).not.toContain('North Shop');
    expect(testId(el, 'overview-evaluated-at')?.textContent).toContain('18:30:00.5');
    expect(overviewRead).toHaveBeenLastCalledWith(accountA, null, 'shops-1');
    el.querySelector<HTMLButtonElement>('[data-testid="overview-first"]')!.click();
    await settle(fixture);
    expect(el.textContent).toContain('North Shop');
  });

  it('restarts the roster from the first page after a 409 on a later shops page', async () => {
    const overviewRead = vi.fn((_: string, __: string | null, after: string | null = null) => after === null
      ? of({ ...overview(accountA, ['Access'], 'North Shop'), nextCursor: 'stale' })
      : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await settle(fixture);
    el.querySelector<HTMLButtonElement>('[data-testid="overview-next"]')!.click();
    await settle(fixture);
    expect(overviewRead.mock.calls.map(call => call[2] ?? null)).toEqual([null, 'stale', null]);
    expect(el.textContent).toContain('North Shop');
    expect(testId(el, 'overview-first')).toBeNull();
  });
});
