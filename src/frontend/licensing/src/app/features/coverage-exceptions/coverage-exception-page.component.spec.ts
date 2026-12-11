import { chooseAdminRecord, emptyAdminLookups } from '../lookups/admin-record-picker.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AdminSessionService } from '../auth/admin-session.service';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import hi from '../../../assets/i18n/hi-IN.json';
import { CoverageExceptionDrafts } from './coverage-exception-drafts';
import { CoverageExceptionPageComponent } from './coverage-exception-page.component';
import type {
  ApproveCoverageExceptionCommand,
  CoverageExceptionApproval,
  CoverageExceptionPreview,
} from './coverage-exception-api.service';
import { requiredValue } from '../../../../tests/helpers/required-value';

const accountId = '33333333-3333-4333-8333-333333333333';
const exceptionId = '44444444-4444-4444-8444-444444444444';
const termId = '55555555-5555-4555-8555-555555555555';
const adminId = '66666666-6666-4666-8666-666666666666';
const northId = '11111111-1111-4111-8111-111111111111';
const southId = '22222222-2222-4222-8222-222222222222';
const hex = 'a'.repeat(64);

const samplePreview: CoverageExceptionPreview = {
  exceptionId, accountId, termId, proposalRevision: 1, sourceHash: hex, termsDigest: hex, grantScopeVersion: 0,
  outgoingShopId: northId, outgoingShopName: 'North', outgoingAffiliationId: northId,
  incomingShopId: southId, incomingShopName: 'South', incomingAffiliationId: southId,
  capacity: 3, memberAllowance: 5, normalRenewalAt: '2028-02-29T04:30:00Z',
  requestedEarlyStartAt: '2028-02-14T10:00:00Z', paidCutoverAt: '2028-02-14T14:00:00Z',
  overlapDisposition: 'CourtesyBridge', observedPermitDeadline: '2028-02-14T14:00:00Z',
  observedAt: '2028-02-14T10:00:00Z', lastContactAt: '2028-02-14T10:00:00Z', lastSynchronizedAt: null,
  observedPermitCount: 1, disconnectedQueuesUnknown: true,
  disconnectedQueuesNotice: 'Disconnected device queues are unknown.',
  billingOwnerUserId: adminId, billingOwnerRevision: 1, billingOwnerCurrent: true, billingOwnerAcknowledged: true,
  outgoingConsent: {
    leg: 'Outgoing',
    shopId: northId,
    shopName: 'North',
    status: 'Accepted',
    eventId: northId,
    actorId: northId,
    authorityVersion: 1,
    activeMembers: 1,
    recordedAt: '2028-02-14T10:00:00Z'
  },
  incomingConsent: {
    leg: 'Incoming',
    shopId: southId,
    shopName: 'South',
    status: 'Accepted',
    eventId: southId,
    actorId: southId,
    authorityVersion: 1,
    activeMembers: 1,
    recordedAt: '2028-02-14T10:00:00Z'
  },
  requestReason: 'Branch moving early', state: 'ReadyForReview', stateReason: null, canApprove: true, blockingReasons: [],
  courtesyGrantWillBeCreated: true, courtesyStartsAt: '2028-02-14T10:00:00Z', courtesyEndsAt: '2028-02-14T14:00:00Z',
  approval: null,
};

const sampleList = {
  accountId, evaluatedAt: '2028-02-14T10:00:00Z',
  items: [{
    exceptionId, accountId, termId, proposalRevision: 1, outgoingShopId: northId, outgoingShopName: 'North',
    incomingShopId: southId, incomingShopName: 'South', normalRenewalAt: '2028-02-29T04:30:00Z',
    requestedEarlyStartAt: '2028-02-14T10:00:00Z', paidCutoverAt: '2028-02-14T14:00:00Z',
    overlapDisposition: 'CourtesyBridge', observedPermitDeadline: '2028-02-14T14:00:00Z',
    state: 'ReadyForReview', outgoingConsentState: 'Accepted', incomingConsentState: 'Accepted',
    outgoingActivation: 'Pending', incomingActivation: 'Pending', courtesyActivation: 'Pending',
    courtesyGrantId: null, createdAt: '2028-02-14T10:00:00Z',
  }],
};

function makeApproval(opKey: string, state = 'Applied'): CoverageExceptionApproval {
  return {
    approvalId: '77777777-7777-4777-8777-777777777777', exceptionId, accountId, termId, generation: 1,
    operationKey: opKey, adminId, disposition: 'CourtesyBridge', reason: 'Verified branch move',
    decidedAt: '2028-02-14T10:01:00Z', state, outcomeReason: null, merchantPermitCount: 1,
    merchantMaxPermitEnd: '2028-02-14T14:00:00Z', courtesyGrantId: '88888888-8888-4888-8888-888888888888',
    courtesyTermId: '99999999-9999-4999-8999-999999999999', courtesyStartsAt: '2028-02-14T10:00:00Z',
    courtesyEndsAt: '2028-02-14T14:00:00Z', paidCutoverAt: '2028-02-14T14:00:00Z',
    normalRenewalAt: '2028-02-29T04:30:00Z', outgoingActivation: 'Acknowledged',
    incomingActivation: 'Waiting', courtesyActivation: 'Applying', appliedAt: '2028-02-14T10:01:05Z',
  };
}

class MemoryDrafts {
  readonly state = new Map<string, { revision: number; pending?: ApproveCoverageExceptionCommand }>();
  private k(s: { admin: string; account: string; order: string }) {
    return `${s.admin}:${s.account}:${s.order}`;
  }
  async read(s: { admin: string; account: string; order: string }) {
    return this.state.get(this.k(s)) ?? { revision: 0 };
  }
  async claim(s: { admin: string; account: string; order: string }, rev: number, pending: ApproveCoverageExceptionCommand) {
    const cur = this.state.get(this.k(s));
    if (cur?.pending)
      return cur;
    const next = { revision: rev, pending };
    this.state.set(this.k(s), next);
    return next;
  }
  async settle(s: { admin: string; account: string; order: string }, key: string) {
    const cur = this.state.get(this.k(s));
    if (cur?.pending?.operationKey === key)
      this.state.set(this.k(s), { revision: cur.revision + 1 });
  }
}

async function flush(fixture: { detectChanges(): void }) {
  for (let i = 0; i < 4; i++) await Promise.resolve();
  fixture.detectChanges();
}

function mount(capabilities: string[] = ['licensing-manager'], drafts = new MemoryDrafts()) {
  const paramMap = new BehaviorSubject(convertToParamMap({ accountId }));
  const queryParamMap = new BehaviorSubject(convertToParamMap({ exception: exceptionId }));
  TestBed.configureTestingModule({
    imports: [adminTestI18n(), CoverageExceptionPageComponent],
    providers: [
      emptyAdminLookups, provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
      { provide: CoverageExceptionDrafts, useValue: drafts },
      {
        provide: AdminSessionService,
        useValue: { adminId: signal(adminId), sessionId: signal('sess-1'), capabilities: signal(capabilities) }
      },
      { provide: ActivatedRoute, useValue: { paramMap: paramMap.asObservable(), queryParamMap: queryParamMap.asObservable(),
        snapshot: { paramMap: paramMap.value, queryParamMap: queryParamMap.value } } },
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(CoverageExceptionPageComponent);
  fixture.detectChanges();
  return { fixture, http, drafts };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CoverageExceptionPageComponent', () => {
  beforeEach(() => vi.restoreAllMocks());
  afterEach(() => TestBed.resetTestingModule());

  it('denies non-Licensing-Manager operators without loading requests', () => {
    const { fixture, http } = mount(['support']);
    expect(fixture.nativeElement.querySelector('[data-testid="exception-denied"]')).not.toBeNull();
    http.verify();
  });

  it('invalidates the first account and its outstanding preview immediately when a new account is picked', async () => {
    const { fixture, http } = mount();
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush(sampleList);
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf' });
    await flush(fixture);
    const preview = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview'));
    chooseAdminRecord(fixture.nativeElement, 'exception-account', '77777777-7777-4777-8777-777777777777');
    fixture.detectChanges();
    preview.flush(samplePreview);
    await flush(fixture);
    expect(fixture.nativeElement.querySelector('[data-testid="exception-preview"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="exception-approve"]')).toBeNull();
    http.verify();
  });

  it('shows unknown disconnected queues, consents, separate courtesy scope and recovers a dropped approval by original key', async () => {
    const drafts = new MemoryDrafts();
    const { fixture, http } = mount(['licensing-manager'], drafts);

    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush(sampleList);
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-1' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview')).flush(samplePreview);
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="exception-unknown-queues"]')?.textContent).toContain('unknown');
    expect(el.querySelector('[data-testid="exception-disposition"]')?.textContent).toContain('Separate auditable courtesy grant');
    expect(el.querySelector('[data-testid="exception-outgoing-consent"]')?.textContent?.trim()).toBe('Accepted');
    expect(el.querySelector('[data-testid="exception-incoming-consent"]')?.textContent).toContain('Accepted');

    const reason = requiredValue(el.querySelector<HTMLTextAreaElement>('[data-testid="exception-reason"]'));
    reason.value = 'Verified branch move';
    reason.dispatchEvent(new Event('input'));
    const check = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="exception-confirm-check"]'));
    check.checked = true;
    check.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="exception-approve"]')).click();
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-2' });
    await flush(fixture);
    const approveReq = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/approve'));
    const frozen = approveReq.request.body as ApproveCoverageExceptionCommand;
    expect(frozen.confirmed).toBe(true);
    expect(frozen.acknowledgedPermitsAndUnknownQueues).toBe(true);
    expect(approveReq.request.headers.get('X-Admin-CSRF')).toBe('csrf-2');

    // Simulate lost response after server commit -> original key is preserved for recovery.
    approveReq.error(new ProgressEvent('error'));
    const checkBtn = await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[data-testid="exception-pending"]')?.textContent).toContain(frozen.operationKey);
      const btn = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="exception-check"]'));
      expect(btn.disabled).toBe(false);
      return btn;
    });

    // Recover using the preserved original key -> settles draft and displays distinct per-leg projection states.
    checkBtn.click();
    await flush(fixture);
    const recReq = http.expectOne(r => r.method === 'GET' && r.url.endsWith(`/operations/${frozen.operationKey}`));
    const approval = makeApproval(frozen.operationKey);
    recReq.flush(approval);
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-3' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview'))
      .flush({ ...samplePreview, canApprove: false, state: 'Applied', approval });
    await flush(fixture);
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush(sampleList);
    await flush(fixture);

    expect(el.querySelector('[data-testid="exception-pending"]')).toBeNull();
    expect(el.querySelector('[data-testid="exception-courtesy-grant"]')?.textContent).toContain(approval.courtesyGrantId);
    expect(el.querySelector('[data-testid="exception-leg-courtesy"]')?.textContent).toContain('Applying');
    expect(el.querySelector('[data-testid="exception-leg-outgoing"]')?.textContent).toContain('Acknowledged');
    http.verify();
  });

  it('preserves the frozen key and links to MFA sign-in when recent MFA has expired', async () => {
    const drafts = new MemoryDrafts();
    const { fixture, http } = mount(['licensing-manager'], drafts);

    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush(sampleList);
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-1' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview')).flush(samplePreview);
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    const reason = requiredValue(el.querySelector<HTMLTextAreaElement>('[data-testid="exception-reason"]'));
    reason.value = 'Verified branch move';
    reason.dispatchEvent(new Event('input'));
    const check = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="exception-confirm-check"]'));
    check.checked = true;
    check.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="exception-approve"]')).click();
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-2' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/approve'))
      .flush({ code: 'Coverage.ExceptionRecentMfaRequired' }, { status: 403, statusText: 'Forbidden' });
    await flush(fixture);

    expect(el.querySelector('[data-testid="exception-pending"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="exception-sign-in"]')).not.toBeNull();
    http.verify();
  });

  it('localizes coverage exception refusal alerts in hi-IN', async () => {
    const { fixture, http } = mount(['licensing-manager']);
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    fixture.detectChanges();
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions'))
      .flush({ code: 'Coverage.ExceptionChanged' }, { status: 409, statusText: 'Conflict' });
    await flush(fixture);
    const alert = fixture.nativeElement.querySelector('[data-testid="exception-error"]')?.textContent?.trim() ?? '';
    expect(alert).toBe(hi.resolution.coverageExceptions.errors.changed);
    http.verify();
  });

  it('localizes a blocked pre-receipt preview, list status, blocking reasons and deadline labels in hi-IN', async () => {
    const { fixture, http } = mount(['licensing-manager']);
    const ce = hi.resolution.coverageExceptions as Record<string, unknown>;
    const states = ce['states'] as Record<string, string>;
    const reasons = (ce['reasons'] ?? {}) as Record<string, string>;
    const fields = (ce['fields'] ?? {}) as Record<string, string>;
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    fixture.detectChanges();

    const blockedList = {
      ...sampleList,
      items: [{ ...sampleList.items[0], state: 'Blocked', paidCutoverAt: '2028-02-14T14:00:00.123456Z' }],
    };
    const blockedPreview: CoverageExceptionPreview = {
      ...samplePreview,
      paidCutoverAt: '2028-02-14T14:00:00.123456Z',
      state: 'Blocked',
      stateReason: null,
      canApprove: false,
      blockingReasons: ['PaidCutoverElapsed', 'ProposalStale'],
      approval: null,
    };
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush(blockedList);
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-hi-blocked' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview')).flush(blockedPreview);
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="exception-receipt"]')).toBeNull();
    expect(el.querySelector('[data-testid="exception-approval-form"]')).toBeNull();
    const rowState = previewLabel(el, '[data-testid="exception-row-state"]');
    const previewPill = previewLabel(el, '[data-testid="exception-preview-pill"]');
    const previewState = previewLabel(el, '[data-testid="exception-preview-state"]');
    const blockingText = el.querySelector('[data-testid="exception-blocking"]')?.textContent ?? '';
    expect(states['Blocked']).toBeTruthy();
    expect(rowState).toBe(states['Blocked']);
    expect(rowState).not.toBe('Blocked');
    expect(previewPill).toBe(states['Blocked']);
    expect(previewState).toBe(states['Blocked']);
    expect(reasons['PaidCutoverElapsed']).toBeTruthy();
    expect(reasons['ProposalStale']).toBeTruthy();
    expect(blockingText).toContain(reasons['PaidCutoverElapsed']);
    expect(blockingText).toContain(reasons['ProposalStale']);
    expect(blockingText).toContain('PaidCutoverElapsed');
    expect(blockingText).toContain('ProposalStale');
    expect(blockingText).not.toContain('Blocking conditions:');
    expect(el.querySelector('[data-testid="exception-preview"]')?.textContent).toContain(fields['paidCutover']);
    expect(el.querySelector('[data-testid="exception-paid-cutover"] time')?.getAttribute('datetime'))
      .toBe('2028-02-14T14:00:00.123456Z');
    expect(el.querySelector('[data-testid="exception-zone-note"]')?.textContent).toContain('Asia/Kolkata (IST, UTC+05:30)');
    http.verify();
  });

  it('localizes stateReason when a pre-receipt blocked preview has no live blockingReasons, and falls back safely for unknown codes',
    async () => {
    const { fixture, http } = mount(['licensing-manager']);
    const ce = hi.resolution.coverageExceptions as Record<string, unknown>;
    const reasons = (ce['reasons'] ?? {}) as Record<string, string>;
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    fixture.detectChanges();

    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush({
      ...sampleList,
      items: [{ ...sampleList.items[0], state: 'FuturePolicyState' }],
    });
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-hi-unknown' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview')).flush({
      ...samplePreview,
      state: 'Blocked',
      stateReason: 'PermitExceedsCutover',
      canApprove: false,
      blockingReasons: ['FuturePolicyHold'],
      outgoingConsent: { ...samplePreview.outgoingConsent, status: 'FutureConsentStatus' },
      approval: null,
    });
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    const rowState = previewLabel(el, '[data-testid="exception-row-state"]');
    const blockingText = el.querySelector('[data-testid="exception-blocking"]')?.textContent ?? '';
    const outConsent = el.querySelector('[data-testid="exception-outgoing-consent"]')?.textContent?.trim() ?? '';
    expect(ce['unknownState']).toBeTruthy();
    expect(ce['unknownReason']).toBeTruthy();
    expect(ce['unknownConsent']).toBeTruthy();
    expect(rowState).toContain(String(ce['unknownState']));
    expect(rowState).toContain('FuturePolicyState');
    expect(blockingText).toContain(String(ce['unknownReason']));
    expect(blockingText).toContain('FuturePolicyHold');
    expect(blockingText).toContain(reasons['PermitExceedsCutover']);
    expect(outConsent).toContain(String(ce['unknownConsent']));
    expect(outConsent).toContain('FutureConsentStatus');
    http.verify();
  });

  it('localizes Aborting approval state, outcome reason and Pending legs in hi-IN (producer-consistent pre-Applied)', async () => {
    const { fixture, http } = mount(['licensing-manager']);
    const ce = hi.resolution.coverageExceptions as Record<string, unknown>;
    const states = ce['states'] as Record<string, string>;
    const activations = ce['activation'] as Record<string, string>;
    const reasons = (ce['reasons'] ?? {}) as Record<string, string>;
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    fixture.detectChanges();

    const approval: CoverageExceptionApproval = {
      ...makeApproval('aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', 'Aborting'),
      outcomeReason: 'ConsentRevoked',
      courtesyGrantId: null,
      courtesyTermId: null,
      courtesyStartsAt: null,
      courtesyEndsAt: null,
      appliedAt: null,
      outgoingActivation: 'Pending',
      courtesyActivation: 'Pending',
      incomingActivation: 'Pending',
    };
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush({
      ...sampleList,
      items: [{ ...sampleList.items[0], state: 'Aborting' }],
    });
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-hi-aborting' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview'))
      .flush({ ...samplePreview, canApprove: false, state: 'Aborting', blockingReasons: ['ApprovalAlreadyRecorded'], approval });
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="exception-receipt-state"]')?.textContent?.trim()).toBe(states['Aborting']);
    expect(el.querySelector('[data-testid="exception-outcome-reason"]')?.textContent).toContain(reasons['ConsentRevoked']);
    expect(el.querySelector('[data-testid="exception-outcome-reason"]')?.textContent).toContain('ConsentRevoked');
    expect(el.querySelector('[data-testid="exception-leg-outgoing"]')?.textContent?.trim()).toBe(activations['Pending']);
    expect(el.querySelector('[data-testid="exception-leg-courtesy"]')?.textContent?.trim()).toBe(activations['Pending']);
    expect(el.querySelector('[data-testid="exception-leg-incoming"]')?.textContent?.trim()).toBe(activations['Pending']);
    http.verify();
  });

  it('localizes Applied approval with Closed and Suspended leg activations in hi-IN (producer-consistent post-Applied)', async () => {
    const { fixture, http } = mount(['licensing-manager']);
    const states = hi.resolution.coverageExceptions.states as Record<string, string>;
    const activations = hi.resolution.coverageExceptions.activation as Record<string, string>;
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    fixture.detectChanges();

    const approval: CoverageExceptionApproval = {
      ...makeApproval('bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', 'Applied'),
      disposition: 'Wait',
      courtesyGrantId: null,
      courtesyTermId: null,
      courtesyStartsAt: null,
      courtesyEndsAt: null,
      outgoingActivation: 'Closed',
      courtesyActivation: 'NotApplicable',
      incomingActivation: 'Suspended',
    };
    http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coverage-replacement-exceptions')).flush({
      ...sampleList,
      items: [{ ...sampleList.items[0], state: 'Applied', overlapDisposition: 'Wait' }],
    });
    await flush(fixture);
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-hi-applied' });
    await flush(fixture);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/preview')).flush({
      ...samplePreview,
      overlapDisposition: 'Wait',
      courtesyGrantWillBeCreated: false,
      courtesyStartsAt: null,
      courtesyEndsAt: null,
      canApprove: false,
      state: 'Applied',
      blockingReasons: ['ApprovalAlreadyRecorded'],
      approval,
    });
    await flush(fixture);

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="exception-receipt-state"]')?.textContent?.trim()).toBe(states['Applied']);
    expect(el.querySelector('[data-testid="exception-leg-outgoing"]')?.textContent?.trim()).toBe(activations['Closed']);
    expect(el.querySelector('[data-testid="exception-leg-courtesy"]')?.textContent?.trim()).toBe(activations['NotApplicable']);
    expect(el.querySelector('[data-testid="exception-leg-incoming"]')?.textContent?.trim()).toBe(activations['Suspended']);
    http.verify();
  });
});

function previewLabel(element: HTMLElement, selector: string): string {
  return element.querySelector(selector)?.textContent?.trim() ?? '';
}
