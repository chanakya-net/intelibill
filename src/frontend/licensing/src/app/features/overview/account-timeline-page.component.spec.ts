import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { convertToParamMap } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import type { AccessOverview, AccountTimeline } from './access-reporting-api.service';
import { paymentLink, refundLink, workflowLinks } from './account-timeline-page.component';

import { accountA, accountB, shop, overview, row, page, setup, settle, testId } from './account-timeline-test-fixture';
import { timelineLinks } from './account-timeline-links';
import { requiredValue } from '../../../../tests/helpers/required-value';

afterEach(() => TestBed.resetTestingModule());

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AccountTimelinePageComponent', () => {
  it('renders only the sections the server authorised, with labelled exact source times', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Access', 'Restrictions', 'Closures', 'Devices', 'Propagation']))),
      timeline: vi.fn(() => of(page([row('a')], null, ['Access', 'Restrictions', 'Closures', 'Devices', 'Propagation']))),
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="overview-evaluated-at"]')?.textContent).toContain('28 Feb 2027, 23:59:59.999999 IST');
    expect(el.querySelector('[data-testid="overview-evaluated-at"] time')?.getAttribute('datetime'))
      .toBe('2027-02-28T18:29:59.999999Z');
    expect(el.querySelector('[data-testid="access-next-change"]')?.textContent).toContain('Paid period ends');
    expect(el.querySelector('[data-testid="propagation-acknowledged"]')?.textContent?.trim()).toBe('2/4');
    expect(el.querySelector('[data-testid="propagation-enforcement"]')?.textContent?.trim()).toBe('Observe-only');
    expect(el.querySelector('[data-testid="propagation-enforcement-activated-at"]')).toBeNull();
    expect(el.querySelector('[data-testid="overview-enforcement"]')?.textContent)
      .toContain('currently observe-only');
    expect(el.querySelector('[data-testid="devices-outstanding"]')?.textContent?.trim()).toBe('1');
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(1);
    expect(el.querySelector('[data-testid="workflow-restrictions"]')?.getAttribute('href'))
      .toBe(`/restrictions?account=${accountA}`);
  });

  it('shows enforced state and exact UTC activation timestamp when propagation carries enforcementActivatedAt', async () => {
    const activatedAt = '2027-02-27T10:00:00.123456Z';
    const base = overview(accountA, ['Access', 'Propagation']);
    const enforced: AccessOverview = {
      ...base,
      items: [{
        ...base.items[0],
        propagation: { ...requiredValue(base.items[0].propagation), enforcementActivatedAt: activatedAt },
      }],
    };
    const { fixture, el } = setup({
      overview: vi.fn(() => of(enforced)),
      timeline: vi.fn(() => of(page([], null, ['Access', 'Propagation']))),
    });
    await settle(fixture);
    expect(testId(el, 'overview-enforcement')?.textContent).toContain('Licence enforcement is active');
    expect(testId(el, 'propagation-enforcement')?.textContent?.trim()).toBe('Enforced');
    const activated = testId(el, 'propagation-enforcement-activated-at');
    expect(activated?.textContent).toContain('27 Feb 2027, 15:30:00.123456 IST');
    expect(activated?.querySelector('time')?.getAttribute('datetime')).toBe(activatedAt);
  });

  it('omits overview enforcement notice when Propagation partition is not authorised', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Access']))),
      timeline: vi.fn(() => of(page([], null, ['Access']))),
    });
    await settle(fixture);
    expect(testId(el, 'overview-enforcement')).toBeNull();
  });

  it('omits commercial and device sections a narrower grant did not receive', async () => {
    const { fixture, el } = setup({
      overview: vi.fn(() => of(overview(accountA, ['Restrictions', 'Devices', 'Propagation']))),
      timeline: vi.fn(() => of(page([], null, ['Restrictions', 'Devices', 'Propagation']))),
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

  it('appends fenced pages from a keyboard-operable button and reauthorizes both sections on conflict', async () => {
    const timeline = vi.fn((_: string, __: string | null, after: string | null) => after === null
      ? of(page([row('a')], 'cursor-1'))
      : after === 'cursor-1' ? of(page([row('b')], 'cursor-2'))
        : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup({ overview: vi.fn(() => of(overview(accountA, ['Access']))), timeline });
    await fixture.whenStable();
    fixture.detectChanges();
    const more = () => requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="timeline-more"]'));
    expect(more().tagName).toBe('BUTTON');
    more().click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(2);
    more().click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="timeline-row"]')).toHaveLength(1);
    expect(timeline.mock.calls.map(call => call[2])).toEqual([null, 'cursor-1', 'cursor-2', null]);
  });

  it('shows unavailable with retry rather than an expiry', async () => {
    const overviewRead = vi.fn(() => throwError(() => new HttpErrorResponse({ status: 503 })));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="timeline-unavailable"]')?.textContent).toContain('This is not an expiry.');
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="timeline-unavailable"] button')).click();
    expect(overviewRead).toHaveBeenCalledTimes(2);
  });

  it('switches locale without reloading evidence', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await fixture.whenStable();
    fixture.detectChanges();
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('h1')?.textContent).toContain('खाता पहुँच समयरेखा');
    expect(el.querySelector('[data-testid="access-basis"]')?.textContent).toContain('भुगतान की गई सदस्यता');
    expect(overviewRead).toHaveBeenCalledTimes(1);
  });

  it('links only existing permission-checked workflows for the live grant', () => {
    const view = overview(accountA, ['Access', 'Commercial', 'Finance', 'Closures', 'Propagation']);
    expect(workflowLinks(view, ['billing'], accountA, null).map(link => link.key)).toEqual(['status']);
    const managerView = overview(accountA, ['Closures', 'CoverageReview']);
    expect(workflowLinks(managerView, ['licensing-manager'], accountA, null).map(link => link.key)).toEqual(['reopening', 'status']);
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

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AccountTimelinePageComponent operator facts and lifetime', () => {
  it('renders price, evidence, revision, basis after the change, account closure and row detail for a commercial grant', async () => {
    const view = { ...overview(accountA, ['Access', 'Commercial', 'Finance', 'Closures', 'Propagation']),
      account: { blocked: false, closedAt: '2027-02-20T10:00:00.000123Z' } };
    const refund = { ...row('r'), kind: 'RefundAccessDecided', mode: 'EndAt', endsAt: '2027-02-25T10:00:00Z',
      previousEndsAt: '2027-03-07T18:30:00Z', commercial: { orderId: null, refundRequestId: 'request-1' } };
    const { fixture, el } = setup({ overview: vi.fn(() => of(view)),
      timeline: vi.fn(() => of(page([refund], null, view.partitions))) }, ['billing']);
    await settle(fixture);
    expect(testId(el, 'access-price')?.textContent).toContain('₹1,499.00');
    expect(testId(el, 'access-evidence')?.textContent).toContain('Complete');
    expect(testId(el, 'access-revision')?.textContent).toContain('Paid subscription t');
    expect(testId(el, 'access-next-change')?.textContent).toContain('In grace period / Paid subscription');
    expect(testId(el, 'account-closed-at')?.textContent).toContain('20 Feb 2027, 15:30:00.000123 IST');
    expect(testId(el, 'timeline-ends')?.textContent).toContain('25 Feb 2027');
    expect(testId(el, 'timeline-previous-ends')?.textContent).toContain('8 Mar 2027');
    expect(el.querySelector('[data-testid="timeline-row"]')?.textContent).toContain('Access ends on the specified date');
    expect(testId(el, 'workflow-refund')?.getAttribute('href')).toBe(`/payments/refunds/${accountA}/request-1/approve`);
  });

  it('says Unknown, not Allowed, when the grant cannot see the agreement and nothing visible blocks trading', async () => {
    const view = overview(accountA, ['Restrictions', 'Devices', 'Propagation']);
    const unknown = { ...view, items: [{ ...view.items[0], trading: 'Unknown' as const }] };
    const { fixture, el } = setup({ overview: vi.fn(() => of(unknown)), timeline: vi.fn(() => of(page([], null, view.partitions))) },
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
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="timeline-more"]')).click();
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
    const next = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="overview-next"]'));
    expect(next.tagName).toBe('BUTTON');
    next.click();
    await settle(fixture);
    expect(el.textContent).toContain('South Shop');
    expect(el.textContent).not.toContain('North Shop');
    expect(testId(el, 'overview-evaluated-at')?.textContent).toContain('00:00:00.5 IST');
    expect(overviewRead).toHaveBeenLastCalledWith(accountA, null, 'shops-1');
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="overview-first"]')).click();
    await settle(fixture);
    expect(el.textContent).toContain('North Shop');
  });

  it('restarts the roster from the first page after a 409 on a later shops page', async () => {
    const overviewRead = vi.fn((_: string, __: string | null, after: string | null = null) => after === null
      ? of({ ...overview(accountA, ['Access'], 'North Shop'), nextCursor: 'stale' })
      : throwError(() => new HttpErrorResponse({ status: 409 })));
    const { fixture, el } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await settle(fixture);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="overview-next"]')).click();
    await settle(fixture);
    expect(overviewRead.mock.calls.map(call => call[2] ?? null)).toEqual([null, 'stale', null]);
    expect(el.textContent).toContain('North Shop');
    expect(testId(el, 'overview-first')).toBeNull();
  });
});

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Persisted reporting authority and workflow scope', () => {
  const paid: AccessOverview['partitions'] = ['Access', 'Commercial', 'Finance', 'Closures', 'Propagation'];
  const support: AccessOverview['partitions'] = ['Access', 'Restrictions', 'Closures', 'Devices', 'Propagation'];

  it.each(['history', 'shops'])('drops a late Billing reply when the %s continuation detects a downgrade', async route => {
    const lateOverview = new Subject<AccessOverview>();
    const lateTimeline = new Subject<AccountTimeline>();
    let partitions = paid;
    const overviewRead = vi.fn((_: string, __: string | null, after: string | null) => after ? lateOverview
      : of({ ...overview(accountA, partitions), nextCursor: partitions === paid ? 'shops' : null }));
    const timeline = vi.fn((_: string, __: string | null, after: string | null) => after ? lateTimeline
      : of(page([row('decision', partitions === paid ? 'order' : null)], partitions === paid ? 'history' : null, partitions)));
    const { el, fixture } = setup({ overview: overviewRead, timeline }, ['billing', 'support']);
    await settle(fixture);
    expect(testId(el, 'access-price')).not.toBeNull();
    expect(testId(el, 'workflow-payment')).not.toBeNull();
    (testId(el, 'overview-next') as HTMLButtonElement).click();
    (testId(el, 'timeline-more') as HTMLButtonElement).click();
    partitions = support;
    const conflict = new HttpErrorResponse({ status: 409 });
    if (route === 'history') {
      lateTimeline.error(conflict);
      lateOverview.next(overview(accountA, paid));
    } else {
      lateOverview.error(conflict);
      lateTimeline.next(page([row('old', 'order')], 'stale', paid));
    }
    await settle(fixture);
    expect(testId(el, 'shop-devices')).not.toBeNull();
    for (const id of ['access-price', 'workflow-payment', 'overview-next', 'timeline-more']) expect(testId(el, id)).toBeNull();
    expect(overviewRead.mock.calls.map(call => call[2])).toEqual([null, 'shops', null]);
    expect(timeline.mock.calls.map(call => call[2])).toEqual([null, 'history', null]);
  });

  it('reconciles different successful first-page permissions before combining the reads', async () => {
    const overviewRead = vi.fn().mockReturnValueOnce(of(overview(accountA, paid))).mockReturnValue(of(overview(accountA, support)));
    const { fixture, el } = setup({ overview: overviewRead, timeline: () => of(page([], null, support)) }, ['billing', 'support']);
    await settle(fixture);
    expect(overviewRead).toHaveBeenCalledTimes(2);
    expect(testId(el, 'access-price')).toBeNull();
    expect(testId(el, 'shop-devices')).not.toBeNull();
  });

  it('keeps malformed shop links from requesting account-wide information', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const timeline = vi.fn(() => of(page([])));
    const { fixture, el, query } = setup({ overview: overviewRead, timeline });
    await settle(fixture);
    expect(testId(el, 'shop-timeline-link')?.getAttribute('href')).toBe(`/accounts/${accountA}/timeline?shop=${shop}`);
    query.next(convertToParamMap({ shop: 'bad' }));
    fixture.detectChanges();
    await settle(fixture);
    expect(el.textContent).toContain('No access reporting exists');
    expect(testId(el, 'access-overview')).toBeNull();
    expect(overviewRead).toHaveBeenCalledTimes(1);
    expect(timeline).toHaveBeenCalledTimes(1);
  });

  it('links the source transfer and handoff exception only for a live coverage reviewer', () => {
    const links = (kind: string, grants = ['licensing-manager'], partitions = ['CoverageReview']) =>
      timelineLinks({ ...row('decision'), kind, exceptionId: 'exception' }, grants, accountA, partitions);
    expect(links('CoverageTransferredOut')).toEqual([{ key: 'transfer', path: `/accounts/${accountA}/coverage-transfers`,
      query: { transfer: 'decision' } }]);
    expect(links('CoverageHandoff')).toEqual([{ key: 'exception', path: `/accounts/${accountA}/coverage-exceptions`,
      query: { exception: 'exception' } }]);
    expect(links('CoverageTransferredIn')).toEqual([]);
    expect(links('CoverageHandoff', ['support'])).toEqual([]);
    expect(links('CoverageTransferredOut', ['licensing-manager'], ['Commercial'])).toEqual([]);
  });

  it('preserves ?account on back and workflow links and offers a clear-shop-filter chip when ?shop is active', async () => {
    const overviewRead = vi.fn(() => of(overview(accountA, ['Access'])));
    const { fixture, el, query } = setup({ overview: overviewRead, timeline: vi.fn(() => of(page([]))) });
    await settle(fixture);
    expect(el.querySelector('a.adm-back-link')?.getAttribute('href')).toBe(`/accounts?account=${accountA}`);
    expect(testId(el, 'workflow-status')?.getAttribute('href')).toBe(`/accounts?account=${accountA}`);
    expect(testId(el, 'shop-filter-chip')).toBeNull();

    query.next(convertToParamMap({ shop }));
    fixture.detectChanges();
    await settle(fixture);
    expect(testId(el, 'shop-filter-chip')).not.toBeNull();
    expect(testId(el, 'clear-shop-filter')).not.toBeNull();
  });
});
