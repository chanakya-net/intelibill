import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import type { SessionState } from '@intelibill/api';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { BehaviorSubject } from 'rxjs';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { AdminSessionService } from '../auth/admin-session.service';
import { emptyAdminLookups } from '../lookups/admin-record-picker.testing';
import { type AccessOverview, AccessReportingApi, type AccountTimeline, type TimelineItem } from './access-reporting-api.service';
import { AccountTimelinePageComponent } from './account-timeline-page.component';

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
        revision: { source: 'paid', termId: 't', decisions: [] },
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

function page(items: TimelineItem[], nextCursor: string | null = null,
  partitions: AccessOverview['partitions'] = ['Access']): AccountTimeline {
  return { accountId: accountA, evaluatedAt: '2027-02-28T00:00:00Z', partitions, items, nextCursor };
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
      emptyAdminLookups,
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

async function settle(fixture: ReturnType<typeof setup>['fixture']) {
  await fixture.whenStable();
  fixture.detectChanges();
}

const testId = (el: HTMLElement, id: string) => el.querySelector(`[data-testid="${id}"]`);

export { accountA, accountB, shop, overview, row, page, setup, settle, testId };
