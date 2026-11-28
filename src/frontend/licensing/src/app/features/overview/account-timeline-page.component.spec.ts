import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { SESSION_PORT, type SessionState } from '@intelibill/api';
import { TranslocoTestingModule } from '@ngneat/transloco';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import { type AccessOverview, AccessReportingApi, type AccountTimeline, type TimelineItem } from './access-reporting-api.service';
import { AccountTimelinePageComponent, paymentLink, workflowLinks } from './account-timeline-page.component';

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
        nextChange: { at: '2027-02-28T18:30:00Z', causes: ['PaidThroughEnds'], stateAfter: 'Grace', basisAfter: 'Paid' },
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
    effectiveAt: null, endsAt: null, scope: 'Shop', shopIds: [shop], revisionSource: 'term-id', revision: null,
    ...(orderId ? { commercial: { orderId, refundRequestId: null } } : {}),
  };
}

function page(items: TimelineItem[], nextCursor: string | null = null): AccountTimeline {
  return { accountId: accountA, evaluatedAt: '2027-02-28T00:00:00Z', partitions: ['Access'], items, nextCursor };
}

function setup(api: Partial<AccessReportingApi>, grants: string[] = ['support'], account = accountA) {
  const capabilities = signal(grants);
  const state = signal<SessionState>('authenticated');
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
      { provide: SESSION_PORT, useValue: { state, capabilities } },
      { provide: AccessReportingApi, useValue: api },
    ],
  });
  const fixture = TestBed.createComponent(AccountTimelinePageComponent);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state, params, query };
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
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(2);
    more().click();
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
