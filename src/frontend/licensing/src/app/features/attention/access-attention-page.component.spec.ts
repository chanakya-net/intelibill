/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { SESSION_PORT, type SessionState } from '@intelibill/api';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { BehaviorSubject, NEVER, Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../assets/i18n/en-IN.json';
import hi from '../../../assets/i18n/hi-IN.json';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import { AccountStatusApi } from '../accounts/account-status-api.service';
import { AccountStatusPageComponent } from '../accounts/account-status-page.component';
import { ComplimentaryGrantApi } from '../accounts/complimentary-grant-api.service';
import { DevicePermitApi } from '../accounts/device-permit-api.service';
import { TrialExtensionApi } from '../accounts/trial-extension-api.service';
import { TrialExtensionDrafts } from '../accounts/trial-extension-drafts';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecoveryApi } from '../auth/recovery/admin-recovery-api.service';
import { ReviewRecoveryPageComponent } from '../auth/recovery/review-recovery-page.component';
import { NotificationPreviewApi } from '../notifications/notification-preview-api.service';
import {
  AccessAttentionApi,
  type AccessAttentionFilter,
  type AccessAttentionResponse,
  accessResolutionLink,
} from './access-attention-api.service';
import { AccessAttentionPageComponent } from './access-attention-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const contract = JSON.parse(
  readFileSync(join(process.cwd(), '../../../tests/contracts/licensing/access-attention-v1.json'), 'utf-8'),
) as { sample: AccessAttentionResponse };
const sample = contract.sample;

afterEach(() => TestBed.resetTestingModule());

function i18nModule() {
  return TranslocoTestingModule.forRoot({
    langs: { 'en-IN': en, 'hi-IN': hi },
    translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
    preloadLangs: true,
  });
}

function setupQueue(
  read: AccessAttentionApi['read'],
  grants: string[] = ['support', 'billing', 'licensing-manager', 'security-administrator', 'admin.recovery.review'],
) {
  const capabilities = signal(grants);
  const state = signal<SessionState>('authenticated');
  const sessionId = signal<string | null>('session-1');
  const adminId = signal<string | null>('admin-1');
  TestBed.configureTestingModule({
    imports: [i18nModule()],
    providers: [
      provideRouter([]),
      { provide: AdminSessionService, useValue: { state, capabilities, adminId, sessionId } },
      { provide: AccessAttentionApi, useValue: { read } },
    ],
  });
  const fixture = TestBed.createComponent(AccessAttentionPageComponent);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state, sessionId, adminId };
}

async function settle(fixture: { whenStable(): Promise<unknown>; detectChanges(): void }) {
  await fixture.whenStable();
  fixture.detectChanges();
}

const text = (el: HTMLElement, id: string) =>
  el.querySelector(`[data-testid="${id}"]`)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

/** Every status value access_attention_facts can emit; each needs a label in all nine locales. */
const liveStatuses = ['Aborting', 'Active', 'Applying', 'AwaitingConsents', 'Blocked', 'Consuming', 'DeadLetter', 'Funded',
  'NeedsResolution', 'NeedsReview', 'Open', 'Pending', 'Preparing', 'ReadyForReview', 'Scheduled'];

function flattenKeys(node: unknown, prefix = ''): string[] {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return [prefix];
  }

  return Object.entries(node as Record<string, unknown>)
    .flatMap(([key, value]) => flattenKeys(value, prefix ? `${prefix}.${key}` : key))
    .sort();
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AccessAttentionPageComponent', () => {
  it('renders saved-vs-applied state, permit observations, owner guidance, pagination and exact workflow routes', async () => {
    const read = vi.fn((_: AccessAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 3), nextCursor: 'cursor-1' })
        : of({ ...sample, items: sample.items.slice(3), nextCursor: null }),
    );
    const { fixture, el } = setupQueue(read);
    await settle(fixture);

    expect(text(el, 'access-count-total')).toContain('5');
    expect(el.querySelectorAll('[data-testid="access-attention-row"]')).toHaveLength(3);
    expect(text(el, 'access-saved-state')).toContain('Saved, waiting for merchant confirmation');
    expect(text(el, 'access-applied-state')).toContain('Account rev 1 · Shop rev 2');
    expect(text(el, 'access-permit-state')).toContain('Observed');
    expect(text(el, 'access-permit-disclaimer')).toContain('do not revoke an already-issued offline permit');

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="access-attention-more"]')).click();
    await settle(fixture);
    expect(read).toHaveBeenLastCalledWith(
      { accountId: null, kind: null, endingWithinMinutes: null, ackAgeMinutes: null },
      'cursor-1',
    );

    const rows = Array.from(el.querySelectorAll<HTMLElement>('[data-testid="access-attention-row"]'));
    expect(rows).toHaveLength(5);
    expect(text(el, 'access-row-guidance')).toContain('Merchant billing owner action required');
    const hrefs = rows.map((row) =>
      requiredValue(row.querySelector<HTMLAnchorElement>('[data-testid="access-attention-action"]')).getAttribute('href'),
    );
    expect(hrefs).toEqual([
      `/restrictions?account=${sample.items[0].accountId}&shop=${sample.items[0].shopId}`,
      `/accounts?account=${sample.items[1].accountId}&focus=grant&term=${sample.items[1].termId}&item=${sample.items[1].itemId}`
        + '&kind=EndingException',
      `/accounts?account=${sample.items[2].accountId}&focus=capacity&term=${sample.items[2].termId}&item=${sample.items[2].itemId}`
        + '&kind=PendingCapacity',
      `/accounts?account=${sample.items[3].accountId}&focus=capacity&term=${sample.items[3].termId}&item=${sample.items[3].itemId}`
        + '&kind=DeliveryDeadLetter',
      `/security/recovery?recovery=${sample.items[4].itemId}`,
    ]);
    expect(accessResolutionLink({ ...sample.items[0].action, shopId: null }, sample.items[0].itemId, 'StaleAcknowledgement').queryParams)
      .toEqual({ account: sample.items[0].accountId });
    expect(
      accessResolutionLink(
        { ...sample.items[0].action, kind: 'InspectShopTimeline' },
        sample.items[0].itemId,
        'StaleAcknowledgement',
      ),
    ).toEqual({
      commands: ['/accounts', sample.items[0].accountId, 'timeline'],
      queryParams: { shop: sample.items[0].shopId },
    });
  });

  it('announces the access result count and moves focus to the first new row after the final page', async () => {
    const read = vi.fn((_: AccessAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 3), nextCursor: 'cursor-1' })
        : of({ ...sample, items: sample.items.slice(3), nextCursor: null }),
    );
    const { fixture, el } = setupQueue(read);
    document.body.appendChild(el);
    await settle(fixture);
    expect(text(el, 'access-attention-result-count')).toBe('Showing 3 of 5 items.');

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="access-attention-more"]')).click();
    await settle(fixture);
    await settle(fixture);
    const rows = Array.from(el.querySelectorAll<HTMLElement>('[data-testid="access-attention-row"]'));
    expect(el.querySelector('[data-testid="access-attention-more"]')).toBeNull();
    expect(document.activeElement).toBe(rows[3]);
    expect(text(el, 'access-attention-result-count')).toBe('Showing 5 of 5 items.');
    const action = requiredValue(rows[0].querySelector('[data-testid="access-attention-action"]'));
    const described = requiredValue(action.getAttribute('aria-describedby')).split(' ')
      .map(id => document.getElementById(id)?.textContent ?? '').join(' ');
    expect(described).toContain(sample.items[0].accountId);
    el.remove();
  });

  it('keeps user-moved filter focus during slow continuation and hands focus to retry then results on 409/503', async () => {
    const held = new Subject<AccessAttentionResponse>();
    const read = vi.fn((_: AccessAttentionFilter, after: string | null) =>
      after === null
        ? of({ ...sample, items: sample.items.slice(0, 3), nextCursor: 'cursor-1' })
        : held.asObservable(),
    );
    const { fixture, el } = setupQueue(read);
    document.body.appendChild(el);
    try {
      await settle(fixture);
      const more = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="access-attention-more"]'));
      const account = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="access-attention-account"]'));
      more.focus();
      more.click();
      fixture.detectChanges();
      account.focus();
      held.next({ ...sample, items: sample.items.slice(3), nextCursor: null });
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
      const failThenRecover = vi.fn((_: AccessAttentionFilter, after: string | null) => {
        calls++;
        if (after === null && calls === 1)
          return of({ ...sample, items: sample.items.slice(0, 3), nextCursor: 'cursor-1' });
        if (after === 'cursor-1')
          return throwError(() => new HttpErrorResponse({ status }));
        return of({ ...sample, items: sample.items, nextCursor: null });
      });
      const retryCase = setupQueue(failThenRecover);
      document.body.appendChild(retryCase.el);
      try {
        await settle(retryCase.fixture);
        const more = requiredValue(retryCase.el.querySelector<HTMLButtonElement>('[data-testid="access-attention-more"]'));
        more.focus();
        more.click();
        await settle(retryCase.fixture);
        await settle(retryCase.fixture);
        expect(retryCase.el.querySelector('[data-testid="access-attention-more"]')).toBeNull();
        const retryBtn = requiredValue(retryCase.el.querySelector<HTMLButtonElement>('[data-testid="access-attention-retry"]'));
        expect(retryBtn).not.toBeNull();
        expect(document.activeElement).toBe(retryBtn);

        retryBtn.click();
        await settle(retryCase.fixture);
        await settle(retryCase.fixture);
        const firstRow = requiredValue(retryCase.el.querySelector<HTMLElement>('[data-testid="access-attention-row"]'));
        expect(document.activeElement).toBe(firstRow);
      } finally {
        retryCase.el.remove();
      }
    }
  });

  it('shows unavailable permit observation and unconfirmed applied state without inventing values', async () => {
    const unavailableItem = {
      ...sample.items[0],
      freshness: {
        ...requiredValue(sample.items[0].freshness),
        appliedAccountRevision: null,
        appliedShopRevision: null,
        merchantAppliedAt: null,
      },
      permit: {
        ...requiredValue(sample.items[0].permit),
        observationState: 'Unavailable' as const,
        devices: 0,
        outstandingPermits: 0,
        knownPermitEnd: null,
      },
    };
    const { fixture, el } = setupQueue(vi.fn(() => of({ ...sample, items: [unavailableItem], nextCursor: null })));
    await settle(fixture);

    expect(text(el, 'access-applied-state')).toContain('Not confirmed yet');
    expect(text(el, 'access-permit-unavailable')).toContain('unavailable');
    expect(el.querySelector('[data-testid="access-permit-state"]')).toBeNull();
  });

  it('scopes filter controls to live role capabilities and supports window filters and reset', async () => {
    const read = vi.fn(() =>
      of({ ...sample, allowedKinds: ['ReviewedRecovery'] as const, items: [sample.items[4]], nextCursor: null }),
    );
    const { fixture, el, capabilities } = setupQueue(read, ['admin.recovery.review']);
    await settle(fixture);

    expect(el.querySelector('[data-testid="access-kind-ReviewedRecovery"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="access-kind-EndingException"]')).toBeNull();
    expect(el.querySelector('[data-testid="access-ending-window"]')).toBeNull();
    expect(el.querySelector('[data-testid="access-ack-window"]')).toBeNull();

    capabilities.set(['licensing-manager']);
    fixture.detectChanges();
    await settle(fixture);

    expect(el.querySelector('[data-testid="access-ending-window"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="access-ack-window"]')).not.toBeNull();

    const ending = requiredValue(el.querySelector<HTMLSelectElement>('[data-testid="access-ending-window"]'));
    ending.value = '10080';
    ending.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(read).toHaveBeenLastCalledWith(
      { accountId: null, kind: null, endingWithinMinutes: 10080, ackAgeMinutes: null },
      null,
    );

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="access-attention-reset"]')).click();
    await settle(fixture);
    expect(read).toHaveBeenLastCalledWith(
      { accountId: null, kind: null, endingWithinMinutes: null, ackAgeMinutes: null },
      null,
    );
  });

  it('clears rendered rows on authority loss, drops stale A->B->A replies and maps 401/403/400/409/503', async () => {
    const first = new Subject<AccessAttentionResponse>();
    const second = new Subject<AccessAttentionResponse>();
    const read = vi
      .fn<AccessAttentionApi['read']>()
      .mockReturnValueOnce(first.asObservable())
      .mockReturnValueOnce(second.asObservable());
    const { fixture, el, capabilities } = setupQueue(read, ['support', 'licensing-manager']);

    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="access-kind-EndingException"]')).click();
    fixture.detectChanges();
    second.next({ ...sample, items: [sample.items[1]], nextCursor: null });
    second.complete();
    await Promise.resolve();
    fixture.detectChanges();

    first.next({ ...sample, items: [sample.items[0]], nextCursor: null });
    first.complete();
    await settle(fixture);
    expect(el.querySelectorAll('[data-testid="access-attention-row"]')).toHaveLength(1);
    expect(el.querySelector('[data-testid="access-attention-row"]')?.getAttribute('data-kind')).toBe('EndingException');

    capabilities.set([]);
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="access-attention-row"]')).toHaveLength(0);
    expect(text(el, 'access-attention-denied')).toContain('does not permit');

    for (const [status, testId] of [
      [401, 'access-attention-session'],
      [403, 'access-attention-denied'],
      [400, 'access-attention-invalid'],
      [409, 'access-attention-restart'],
      [503, 'access-attention-unavailable'],
    ] as const) {
      TestBed.resetTestingModule();
      const errSetup = setupQueue(
        vi.fn(() => throwError(() => new HttpErrorResponse({ status }))),
        ['support'],
      );
      await settle(errSetup.fixture);
      expect(errSetup.el.querySelector(`[data-testid="${testId}"]`)).not.toBeNull();
    }
  });

  it('keeps accessAttention translation keys and placeholders aligned across all nine locales', () => {
    const base = flattenKeys(en.accessAttention);
    for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      const file = JSON.parse(
        readFileSync(join(process.cwd(), `src/assets/i18n/${code}.json`), 'utf-8'),
      ) as { accessAttention?: { status?: Record<string, string> } };
      expect(file.accessAttention, `${code} missing accessAttention`).toBeTruthy();
      expect(flattenKeys(file.accessAttention), `${code} key mismatch`).toEqual(base);
      expect(Object.keys(file.accessAttention?.status ?? {}).sort(), `${code} status labels`).toEqual(liveStatuses);
    }
  });
});

type SampleItem = AccessAttentionResponse['items'][number];

function linkParams(item: SampleItem, focus: string): Record<string, string> {
  return { account: requiredValue(item.accountId), focus, term: requiredValue(item.termId), item: item.itemId };
}

async function setupAccountStatus(
  params: Record<string, string>,
  readItem: AccessAttentionApi['readItem'],
  grants: string[] = ['licensing-manager'],
) {
  const query = new BehaviorSubject(convertToParamMap(params));
  const readStatus = vi.fn(() => of({ evaluatedAt: sample.evaluatedAt, items: [] }));
  const state = signal<SessionState>('authenticated');
  TestBed.configureTestingModule({
    imports: [i18nModule()],
    providers: [
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { queryParamMap: query.asObservable() } },
      { provide: SESSION_PORT, useValue: { state, capabilities: signal(grants) } },
      { provide: AccountStatusApi, useValue: { read: readStatus, closures: () => of([]) } },
      { provide: AccessAttentionApi, useValue: { readItem } },
      {
        provide: AdminSessionService,
        useValue: { capabilities: signal(grants), adminId: signal('admin-1'), sessionId: signal('session-1') }
      },
      { provide: ComplimentaryGrantApi, useValue: {} },
      { provide: DevicePermitApi, useValue: { read: () => NEVER } },
      { provide: NotificationPreviewApi, useValue: { read: () => NEVER } },
      { provide: TrialExtensionApi, useValue: {} },
      { provide: TrialExtensionDrafts, useValue: { read: () => Promise.resolve(null) } },
    ],
  });
  const fixture = TestBed.createComponent(AccountStatusPageComponent);
  fixture.detectChanges();
  await settle(fixture);
  return { fixture, el: fixture.nativeElement as HTMLElement, query, readStatus };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Guarded direct-link destinations', () => {
  it('revalidates linked account items on AccountStatusPageComponent and handles resolved or invalid links', async () => {
    const readItem = vi
      .fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(of({ ...sample, items: [sample.items[1]] }))
      .mockReturnValueOnce(of({ ...sample, items: [] }));
    const { fixture, el, query, readStatus } = await setupAccountStatus(linkParams(sample.items[1], 'grant'), readItem);

    expect(readStatus).toHaveBeenCalledWith(sample.items[1].accountId);
    expect(readItem).toHaveBeenCalledWith('EndingException', sample.items[1].itemId, sample.items[1].accountId);
    expect(text(el, 'linked-attention-banner')).toContain('ComplimentaryGrant');
    expect(el.querySelector('[data-testid="focused-grant-panel"]')).not.toBeNull();

    query.next(convertToParamMap({ account: requiredValue(sample.items[2].accountId), focus: 'capacity', item: sample.items[2].itemId }));
    fixture.detectChanges();
    await settle(fixture);
    expect(readItem).toHaveBeenLastCalledWith('PendingCapacity', sample.items[2].itemId, sample.items[2].accountId);
    expect(text(el, 'linked-attention-resolved')).toContain('no longer open');

    query.next(convertToParamMap({ account: 'not-a-uuid', focus: 'grant' }));
    fixture.detectChanges();
    expect(text(el, 'linked-attention-invalid')).toContain('invalid');
    expect(el.querySelector('#status-account')).not.toBeNull();
  });

  it('revalidates a dead-lettered capacity command under its own kind and rejects focus-incompatible kinds', async () => {
    const deadLetter = sample.items[3];
    const params = { ...accessResolutionLink(deadLetter.action, deadLetter.itemId, deadLetter.itemKind).queryParams };
    expect(params).toEqual({ ...linkParams(deadLetter, 'capacity'), kind: 'DeliveryDeadLetter' });
    const readItem = vi.fn<AccessAttentionApi['readItem']>(() => of({ ...sample, items: [deadLetter] }));
    const { fixture, el, query } = await setupAccountStatus(params, readItem);

    expect(readItem).toHaveBeenCalledWith('DeliveryDeadLetter', deadLetter.itemId, deadLetter.accountId);
    expect(text(el, 'linked-attention-banner')).toContain('CapacityCommandDelivery');

    for (const kind of ['EndingException', 'StaleAcknowledgement', 'Bogus']) {
      query.next(convertToParamMap({ ...params, kind }));
      fixture.detectChanges();
      expect(text(el, 'linked-attention-invalid'), kind).toContain('invalid');
    }
    query.next(convertToParamMap({ ...linkParams(sample.items[1], 'grant'), kind: 'DeliveryDeadLetter' }));
    fixture.detectChanges();
    expect(text(el, 'linked-attention-invalid')).toContain('invalid');
    expect(readItem).toHaveBeenCalledTimes(1);
  });

  it('recovers a transient linked account read without user action', async () => {
    const readItem = vi.fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(of({ ...sample, items: [sample.items[1]] }));
    const { el } = await setupAccountStatus(linkParams(sample.items[1], 'grant'), readItem);

    expect(readItem).toHaveBeenCalledTimes(2);
    expect(readItem).toHaveBeenNthCalledWith(2, 'EndingException', sample.items[1].itemId, sample.items[1].accountId);
    expect(text(el, 'linked-attention-banner')).toContain('ComplimentaryGrant');
  });

  it('drops a scheduled retry when the linked account changes', async () => {
    const readItem = vi.fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(of({ ...sample, items: [] }));
    const { fixture, el, query } = await setupAccountStatus({}, readItem);

    query.next(convertToParamMap(linkParams(sample.items[1], 'grant')));
    fixture.detectChanges();
    query.next(convertToParamMap(linkParams(sample.items[2], 'capacity')));
    fixture.detectChanges();
    await settle(fixture);

    expect(readItem).toHaveBeenCalledTimes(2);
    expect(readItem).toHaveBeenLastCalledWith('PendingCapacity', sample.items[2].itemId, sample.items[2].accountId);
    expect(text(el, 'linked-attention-resolved')).toContain('no longer open');
  });

  it('denies linked items to lookup-only grants and reports an ended session while revalidating', async () => {
    const readItem = vi.fn<AccessAttentionApi['readItem']>(() => NEVER);
    const denied = await setupAccountStatus(linkParams(sample.items[3], 'capacity'), readItem, ['security-administrator']);
    expect(text(denied.el, 'linked-attention-denied')).toContain('does not permit');
    expect(readItem).not.toHaveBeenCalled();

    TestBed.resetTestingModule();
    const expired = vi.fn<AccessAttentionApi['readItem']>(() => throwError(() => new HttpErrorResponse({ status: 401 })));
    const session = await setupAccountStatus(linkParams(sample.items[2], 'capacity'), expired);
    expect(text(session.el, 'linked-attention-session')).toContain('Sign in again');
    expect(expired).toHaveBeenCalledTimes(1);
  });

  it('revalidates opaque open recoveries on ReviewRecoveryPageComponent without PII or auto-submit', async () => {
    const query = new BehaviorSubject(convertToParamMap({ recovery: sample.items[4].itemId }));
    const review = vi.fn();
    const readItem = vi
      .fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(of({ ...sample, items: [sample.items[4]] }))
      .mockReturnValueOnce(of({ ...sample, items: [] }));
    const capabilities = signal(['admin.recovery.review']);
    const state = signal<SessionState>('authenticated');
    TestBed.configureTestingModule({
      imports: [i18nModule()],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: query.asObservable() } },
        {
          provide: AdminSessionService,
          useValue: { state, capabilities, adminId: signal('owner-1'), sessionId: signal('session-1') },
        },
        { provide: AdminRecoveryApi, useValue: { context: () => of({ requestToken: 'csrf-1' }), review } },
        { provide: AccessAttentionApi, useValue: { readItem } },
      ],
    });
    const fixture = TestBed.createComponent(ReviewRecoveryPageComponent);
    fixture.detectChanges();
    await settle(fixture);

    const el = fixture.nativeElement as HTMLElement;
    expect(text(el, 'linked-recovery-id')).toBe(sample.items[4].itemId);
    expect(text(el, 'linked-recovery-reason')).toBe('AuthenticatorLost');
    expect(el.querySelector('[data-testid="reset-code"]')).toBeNull();
    expect(review).not.toHaveBeenCalled();

    query.next(convertToParamMap({ recovery: '11111111-1111-4111-8111-111111111111' }));
    fixture.detectChanges();
    await settle(fixture);
    expect(text(el, 'linked-recovery-resolved')).toContain('no longer open');

    capabilities.set(['support']);
    fixture.detectChanges();
    expect(text(el, 'linked-recovery-denied')).toContain('Platform Owners');

    query.next(convertToParamMap({ recovery: 'bad-id' }));
    fixture.detectChanges();
    expect(text(el, 'linked-recovery-invalid')).toContain('invalid');
  });

  it('localizes linked account and recovery outcomes, retry controls and exact subsecond recovery expiry in hi-IN', async () => {
    const expiry = '2028-02-29T18:30:59.123456Z';
    let accountAttempts = 0;
    const accountReadItem = vi.fn<AccessAttentionApi['readItem']>(() => {
      accountAttempts++;
      if (accountAttempts <= 2)
        return throwError(() => new HttpErrorResponse({ status: 503 }));
      return of({ ...sample, items: [] });
    });
    const accountView = await setupAccountStatus(linkParams(sample.items[1], 'grant'), accountReadItem);
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    accountView.fixture.detectChanges();
    expect(text(accountView.el, 'linked-attention-unavailable')).toContain(hi.resolution.account.linkedUnavailable);
    requiredValue(accountView.el.querySelector<HTMLButtonElement>('[data-testid="linked-attention-retry"]')).click();
    await settle(accountView.fixture);
    expect(text(accountView.el, 'linked-attention-resolved')).toBe(hi.resolution.account.linkedResolved);
    TestBed.resetTestingModule();

    let recoveryAttempts = 0;
    const recoveryItem = {
      ...sample.items[4],
      recovery: { ...requiredValue(sample.items[4].recovery), expiresAt: expiry },
    };
    const recoveryReadItem = vi.fn<AccessAttentionApi['readItem']>(() => {
      recoveryAttempts++;
      if (recoveryAttempts === 1)
        return throwError(() => new HttpErrorResponse({ status: 503 }));
      return of({ ...sample, items: [recoveryItem] });
    });
    const query = new BehaviorSubject(convertToParamMap({ recovery: recoveryItem.itemId }));
    TestBed.configureTestingModule({
      imports: [i18nModule()],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: query.asObservable() } },
        {
          provide: AdminSessionService,
          useValue: {
            state: signal<SessionState>('authenticated'),
            capabilities: signal(['admin.recovery.review']),
            adminId: signal('owner-1'),
            sessionId: signal('session-1'),
          },
        },
        { provide: AdminRecoveryApi, useValue: { context: () => of({ requestToken: 'csrf-1' }), review: vi.fn() } },
        { provide: AccessAttentionApi, useValue: { readItem: recoveryReadItem } },
      ],
    });
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    const fixture = TestBed.createComponent(ReviewRecoveryPageComponent);
    fixture.detectChanges();
    await settle(fixture);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent?.trim()).toBe(hi.resolution.recovery.title);
    expect(text(el, 'linked-recovery-unavailable')).toContain(hi.resolution.recovery.unavailable);
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="linked-recovery-retry"]')).click();
    await settle(fixture);
    const expiresCell = requiredValue(el.querySelector('[data-testid="linked-recovery-expires"]'));
    expect(expiresCell.querySelector('time')?.getAttribute('datetime')).toBe(expiry);
    expect(expiresCell.textContent).toContain('1 मार्च 2028, 00:00:59.123456 IST');
    expect(expiresCell.textContent).toContain('29 फ़र॰ 2028, 18:30:59.123456 UTC');
  });

  it('hands off keyboard focus after linked recovery retry succeeds or fails again, without stealing focus moved elsewhere', async () => {
    const recoveryItem = sample.items[4];
    const pending = new Subject<AccessAttentionResponse>();
    const readItem = vi
      .fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(of({ ...sample, items: [recoveryItem] }))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(pending.asObservable());
    const query = new BehaviorSubject(convertToParamMap({ recovery: recoveryItem.itemId }));
    TestBed.configureTestingModule({
      imports: [i18nModule()],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: query.asObservable() } },
        {
          provide: AdminSessionService,
          useValue: {
            state: signal<SessionState>('authenticated'),
            capabilities: signal(['admin.recovery.review']),
            adminId: signal('owner-1'),
            sessionId: signal('session-1'),
          },
        },
        { provide: AdminRecoveryApi, useValue: { context: () => of({ requestToken: 'csrf-1' }), review: vi.fn() } },
        { provide: AccessAttentionApi, useValue: { readItem } },
      ],
    });
    const fixture = TestBed.createComponent(ReviewRecoveryPageComponent);
    const el = fixture.nativeElement as HTMLElement;
    document.body.appendChild(el);
    try {
      fixture.detectChanges();
      await settle(fixture);

      // Retry -> second 503 -> replacement retry button keeps focus.
      const firstRetry = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="linked-recovery-retry"]'));
      firstRetry.focus();
      firstRetry.click();
      await settle(fixture);
      await settle(fixture);
      const secondRetry = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="linked-recovery-retry"]'));
      expect(document.activeElement).toBe(secondRetry);

      // Retry -> open recovery card loads -> card has live region and heading receives focus (not BODY).
      secondRetry.click();
      await settle(fixture);
      await settle(fixture);
      const card = requiredValue(el.querySelector<HTMLElement>('[data-testid="linked-recovery-card"]'));
      expect(card.closest('[role="status"],[aria-live]')).not.toBeNull();
      expect(document.activeElement).toBe(el.querySelector('#linked-recovery-heading'));

      // Slow retry where operator tabs to email input during the read -> email input keeps focus.
      query.next(convertToParamMap({ recovery: '11111111-1111-4111-8111-111111111111' }));
      fixture.detectChanges();
      await settle(fixture);
      const thirdRetry = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="linked-recovery-retry"]'));
      thirdRetry.focus();
      thirdRetry.click();
      fixture.detectChanges();
      const emailInput = requiredValue(el.querySelector<HTMLInputElement>('#review-email'));
      emailInput.focus();
      pending.next({ ...sample, items: [] });
      pending.complete();
      await settle(fixture);
      await settle(fixture);
      expect(text(el, 'linked-recovery-resolved')).toContain('no longer open');
      expect(document.activeElement).toBe(emailInput);
    } finally {
      el.remove();
    }
  });

  it('hands off keyboard focus after linked account attention retry succeeds or fails again, without stealing focus moved elsewhere',
    async () => {
    const pending = new Subject<AccessAttentionResponse>();
    const readItem = vi
      .fn<AccessAttentionApi['readItem']>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(of({ ...sample, items: [sample.items[1]] }))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValueOnce(pending.asObservable());
    const view = await setupAccountStatus(linkParams(sample.items[1], 'grant'), readItem);
    document.body.appendChild(view.el);
    try {
      const firstRetry = requiredValue(view.el.querySelector<HTMLButtonElement>('[data-testid="linked-attention-retry"]'));
      firstRetry.focus();
      firstRetry.click();
      await settle(view.fixture);
      await settle(view.fixture);
      const secondRetry = requiredValue(view.el.querySelector<HTMLButtonElement>('[data-testid="linked-attention-retry"]'));
      expect(document.activeElement).toBe(secondRetry);

      secondRetry.click();
      await settle(view.fixture);
      await settle(view.fixture);
      const banner = requiredValue(view.el.querySelector<HTMLElement>('[data-testid="linked-attention-banner"]'));
      expect(banner.closest('[role="status"],[aria-live]')).not.toBeNull();
      expect(document.activeElement).toBe(view.el.querySelector('#linked-attention-heading'));

      // Re-trigger via query change, then move focus to #status-account during the slow manual retry.
      view.query.next(
        convertToParamMap({ account: requiredValue(sample.items[2].accountId), focus: 'capacity', item: sample.items[2].itemId })
      );
      view.fixture.detectChanges();
      await settle(view.fixture);
      const thirdRetry = requiredValue(view.el.querySelector<HTMLButtonElement>('[data-testid="linked-attention-retry"]'));
      thirdRetry.focus();
      thirdRetry.click();
      view.fixture.detectChanges();
      const accountInput = requiredValue(view.el.querySelector<HTMLInputElement>('#status-account'));
      accountInput.focus();
      pending.next({ ...sample, items: [] });
      pending.complete();
      await settle(view.fixture);
      await settle(view.fixture);
      expect(text(view.el, 'linked-attention-resolved')).toContain('no longer open');
      expect(document.activeElement).toBe(accountInput);
    } finally {
      view.el.remove();
    }
  });
});
