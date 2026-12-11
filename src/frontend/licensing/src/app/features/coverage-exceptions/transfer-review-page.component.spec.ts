import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import hi from '../../../assets/i18n/hi-IN.json';
import { AdminSessionService } from '../auth/admin-session.service';
import { emptyAdminLookups } from '../lookups/admin-record-picker.testing';
import { TransferDrafts, TransferReviewApi, type TransferCommand, type TransferReceipt, type TransferReview } from './transfer-review-api';
import { TransferReviewPageComponent } from './transfer-review-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const source = '11111111-1111-4111-8111-111111111111';
const transfer = '22222222-2222-4222-8222-222222222222';
const destination = '44444444-4444-4444-8444-444444444444';
const shopId = '55555555-5555-4555-8555-555555555555';

function mount(capabilities = ['licensing-manager']) {
  let frozen: TransferCommand | undefined;
  const scope = { admin: 'reviewer', account: source, order: transfer };
  const drafts = {
    read: vi.fn(async () => ({ revision: 0, pending: frozen })),
    claim: vi.fn(async (_scope, revision, cmd) => ({ revision, pending: frozen ??= cmd })),
    settle: vi.fn(async () => {
      frozen = undefined;
    }),
  };
  const review: TransferReview = {
    transferId: transfer, shopId, sourceAccountId: source, destinationAccountId: destination,
    shopName: 'North', sourceAccountName: 'Original', destinationAccountName: 'New payer',
    sourceTerms: [], destinationTerms: [], consents: [],
    treatment: 'ReviewedAllocation', cutoverAt: '2028-02-16T10:00:00Z', sourcePaidThroughAt: '2028-02-29T04:30:00Z',
    reviewDigest: 'a'.repeat(64), memberAllowance: 5, observedPermitCount: 1, observedPermitDeadline: null,
    blocker: null, approvalState: null,
  };
  const api = {
    list: vi.fn(async () => []), preview: vi.fn(async (): Promise<TransferReview> => review),
    decide: vi.fn(async (_account, _id, _session, cmd: TransferCommand, lookup: boolean): Promise<TransferReceipt> => {
      if (!lookup)
        throw new Error('Lost approval response');
      return { transferId: transfer, operationKey: cmd.operationKey, state: 'Applied', outcomeReason: null };
    }),
  };
  const paramMap = convertToParamMap({ accountId: source }), queryParamMap = convertToParamMap({ transfer });
  TestBed.configureTestingModule({ imports: [adminTestI18n(), TransferReviewPageComponent], providers: [
    emptyAdminLookups, provideRouter([]), { provide: AdminSessionService, useValue: {
      adminId: signal('reviewer'), sessionId: signal('session'), capabilities: signal(capabilities),
    } }, { provide: TransferDrafts, useValue: drafts }, { provide: TransferReviewApi, useValue: api },
    { provide: ActivatedRoute, useValue: { paramMap: of(paramMap), queryParamMap: of(queryParamMap),
        snapshot: { paramMap, queryParamMap } } },
  ] });
  return { scope, drafts, api, create: () => TestBed.createComponent(TransferReviewPageComponent), pending: () => frozen };
}

async function render(fixture: ComponentFixture<TransferReviewPageComponent>) {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('coverage transfer review', () => {
  it('requires Licensing Manager access before reading account data', async () => {
    const ui = mount(['support']);
    const el = await render(ui.create());
    expect(el.textContent).toContain('Licensing Manager access is required');
    expect(ui.api.list).not.toHaveBeenCalled();
  });

  it.each(['lost response', 'changed terms'])('recovers the saved decision after %s', async failure => {
    const ui = mount();
    if (failure === 'changed terms')
      ui.api.decide.mockRejectedValueOnce(new HttpErrorResponse({
      status: 409, error: { code: 'Coverage.TransferChanged' },
    }));
    const fixture = ui.create(), el = await render(fixture);
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.textContent).toContain('Carry one funded slot for North');
    });
    const reason = requiredValue(el.querySelector<HTMLTextAreaElement>('[data-testid="transfer-reason"]'));
    const checked = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="transfer-confirm-check"]'));
    reason.value = 'Owners confirmed the exact interval';
    reason.dispatchEvent(new Event('input'));
    checked.checked = true;
    checked.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="transfer-approve"]')).click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.textContent).toContain(failure === 'lost response' ? 'Outcome unconfirmed' : 'Check the saved decision');
    });
    const frozen = requiredValue(ui.pending());
    expect(frozen.acknowledgedHistoricalBillsStay).toBe(true);
    expect(ui.drafts.claim).toHaveBeenCalledWith(ui.scope, 0, frozen);
    fixture.destroy();
    if (failure === 'changed terms') {
      ui.api.list.mockRejectedValueOnce(new Error('List unavailable'));
      ui.api.preview.mockRejectedValueOnce(new Error('Preview unavailable'));
    }
    const reopened = ui.create(), page = await render(reopened);
    await vi.waitFor(() => {
      reopened.detectChanges();
      expect(page.textContent).toContain(frozen.operationKey);
      expect(page.querySelector<HTMLButtonElement>('[data-testid="transfer-check"]')?.disabled).toBe(false);
    });
    requiredValue(page.querySelector<HTMLButtonElement>('[data-testid="transfer-check"]')).click();
    await vi.waitFor(() => {
      reopened.detectChanges();
      expect(page.textContent).toContain('Applied');
    });
    expect(ui.api.decide).toHaveBeenLastCalledWith(source, transfer, 'session', frozen, true);
    expect(page.textContent).toContain('Applied');
    expect(ui.drafts.settle).toHaveBeenCalledWith(ui.scope, frozen.operationKey);
  });

  it('localizes transfer refusal alerts and outcomes in hi-IN', async () => {
    const ui = mount();
    ui.api.preview.mockRejectedValueOnce(new Error('offline'));
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    const fixture = ui.create();
    const el = await render(fixture);
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[role="alert"]')?.textContent?.trim())
        .toBe(hi.resolution.coverageTransfers.errors.loadFailed);
    });
  });

  it('localizes restored Scheduled preview and PendingActivation lookup outcomes in hi-IN', async () => {
    const ui = mount();
    const states = hi.resolution.coverageTransfers.states as Record<string, string>;
    const savedCmd: TransferCommand = {
      operationKey: '33333333-3333-4333-8333-333333333333',
      reason: 'Owners confirmed transfer',
      expectedReviewDigest: 'a'.repeat(64),
      treatment: 'ReviewedAllocation',
      cutoverAt: '2028-02-16T10:00:00Z',
      paidThroughAt: '2028-02-29T04:30:00Z',
      acknowledgedAllocation: true,
      acknowledgedPermitsAndUnknownQueues: true,
      acknowledgedHistoricalBillsStay: true,
    };
    ui.drafts.read.mockResolvedValue({ revision: 1, pending: savedCmd });
    const baseReview = await ui.api.preview();
    ui.api.preview.mockResolvedValue({ ...baseReview, approvalState: 'Scheduled' });
    ui.api.decide.mockResolvedValueOnce({
      transferId: transfer, operationKey: savedCmd.operationKey, state: 'PendingActivation', outcomeReason: null,
    });

    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    const fixture = ui.create();
    const el = await render(fixture);
    await vi.waitFor(() => {
      fixture.detectChanges();
      const text = el.querySelector('[data-testid="transfer-outcome"]')?.textContent?.trim() ?? '';
      expect(text).toBe(states['Scheduled']);
      expect(text).not.toContain('Scheduled');
    });

    const checkBtn = requiredValue(Array.from(el.querySelectorAll<HTMLButtonElement>('button'))
      .find(btn => btn.textContent?.includes(hi.resolution.coverageTransfers.checkSaved)));
    checkBtn.click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      const text = el.querySelector('[data-testid="transfer-outcome"]')?.textContent?.trim() ?? '';
      expect(text).toBe(states['PendingActivation']);
      expect(text).not.toContain('Pending Activation');
      expect(text).not.toContain('PendingActivation');
    });
    expect(ui.drafts.settle).not.toHaveBeenCalled();
  });

  it('localizes an OutstandingPermit blocked transfer preview, consents and permit deadline in hi-IN', async () => {
    const ui = mount();
    const ct = hi.resolution.coverageTransfers as Record<string, unknown>;
    const reasons = (ct['reasons'] ?? {}) as Record<string, string>;
    const purposes = (ct['consentPurposes'] ?? {}) as Record<string, string>;
    const statuses = (ct['consentStatuses'] ?? {}) as Record<string, string>;
    const baseReview = await ui.api.preview();
    ui.api.preview.mockResolvedValue({
      ...baseReview,
      observedPermitCount: 2,
      observedPermitDeadline: '2028-02-17T10:00:00.123456Z',
      consents: [
        { purpose: 'SourceBillingOwner', status: 'Accepted' },
        { purpose: 'DestinationBillingOwner', status: 'AwaitingConsent' },
        { purpose: 'ShopOwner', status: 'Stale' },
      ],
      blocker: 'OutstandingPermit',
      approvalState: null,
    });

    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    const fixture = ui.create();
    const el = await render(fixture);
    await vi.waitFor(() => {
      fixture.detectChanges();
      const blockerText = el.querySelector('[data-testid="transfer-blocker"]')?.textContent ?? '';
      expect(reasons['OutstandingPermit']).toBeTruthy();
      expect(blockerText).toContain(hi.resolution.coverageTransfers.reviewRequired);
      expect(blockerText).toContain(reasons['OutstandingPermit']);
      expect(blockerText).toContain('OutstandingPermit');
      expect(blockerText).not.toContain('Outstanding Permit');
    });

    const body = el.querySelector('[data-testid="transfer-allocation"]')?.textContent ?? '';
    expect(body).toContain(purposes['SourceBillingOwner']);
    expect(body).toContain(statuses['AwaitingConsent']);
    expect(body).toContain(statuses['Stale']);
    expect(body).not.toContain('Source Billing Owner');
    expect(body).not.toContain('Awaiting Consent');
    expect(el.querySelector('[data-testid="transfer-permit-deadline"] time')?.getAttribute('datetime'))
      .toBe('2028-02-17T10:00:00.123456Z');
    expect(el.querySelector('[data-testid="transfer-zone-note"]')?.textContent).toContain('Asia/Kolkata (IST, UTC+05:30)');
  });

  it('uses explicit localized outcome reasons and safe localized fallback for unknown transfer codes in hi-IN', async () => {
    const ui = mount();
    const ct = hi.resolution.coverageTransfers as Record<string, unknown>;
    const reasons = (ct['reasons'] ?? {}) as Record<string, string>;
    const baseReview = await ui.api.preview();
    ui.api.preview.mockResolvedValue({
      ...baseReview,
      blocker: 'FutureTransferHold',
      approvalState: null,
    });

    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    const fixture = ui.create();
    const el = await render(fixture);
    await vi.waitFor(() => {
      fixture.detectChanges();
      const blockerText = el.querySelector('[data-testid="transfer-blocker"]')?.textContent ?? '';
      expect(ct['unknownReason']).toBeTruthy();
      expect(blockerText).toContain(String(ct['unknownReason']));
      expect(blockerText).toContain('FutureTransferHold');
      expect(blockerText).not.toContain('Future Transfer Hold');
    });

    const savedCmd: TransferCommand = {
      operationKey: '33333333-3333-4333-8333-333333333333',
      reason: 'Owners confirmed transfer',
      expectedReviewDigest: 'a'.repeat(64),
      treatment: 'ReviewedAllocation',
      cutoverAt: '2028-02-16T10:00:00Z',
      paidThroughAt: '2028-02-29T04:30:00Z',
      acknowledgedAllocation: true,
      acknowledgedPermitsAndUnknownQueues: true,
      acknowledgedHistoricalBillsStay: true,
    };
    ui.drafts.read.mockResolvedValue({ revision: 1, pending: savedCmd });
    ui.api.preview.mockResolvedValue({ ...baseReview, blocker: null, approvalState: 'NeedsReview' });
    ui.api.decide.mockResolvedValueOnce({
      transferId: transfer, operationKey: savedCmd.operationKey, state: 'NeedsReview', outcomeReason: 'PermitCrossesCutover',
    });

    const fixture2 = ui.create();
    const el2 = await render(fixture2);
    const checkBtn = await vi.waitFor(() => {
      fixture2.detectChanges();
      const btn = Array.from(el2.querySelectorAll<HTMLButtonElement>('button'))
        .find(b => b.textContent?.includes(hi.resolution.coverageTransfers.checkSaved));
      expect(btn).toBeTruthy();
      expect(requiredValue(btn).disabled).toBe(false);
      return requiredValue(btn);
    });
    checkBtn.click();
    await vi.waitFor(() => {
      fixture2.detectChanges();
      const outcome = el2.querySelector('[data-testid="transfer-outcome"]')?.textContent ?? '';
      expect(outcome).toContain(hi.resolution.coverageTransfers.states.NeedsReview);
      expect(outcome).toContain(reasons['PermitCrossesCutover']);
      expect(outcome).toContain('PermitCrossesCutover');
      expect(outcome).not.toContain('Permit Crosses Cutover');
    });
  });

  it('preserves ?account on back-link, refreshes on demand, and shows safe MFA returnTo link when recent MFA is required', async () => {
    const ui = mount();
    ui.api.decide.mockRejectedValueOnce(new HttpErrorResponse({
      status: 403, error: { code: 'Coverage.ExceptionRecentMfaRequired' },
    }));
    const fixture = ui.create();
    const el = await render(fixture);
    expect(el.querySelector('a.adm-back-link')?.getAttribute('href')).toBe(`/accounts?account=${source}`);

    const refreshBtn = await vi.waitFor(() => {
      fixture.detectChanges();
      const btn = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="transfer-refresh"]'));
      expect(btn.disabled).toBe(false);
      return btn;
    });
    refreshBtn.click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(ui.api.list).toHaveBeenCalledTimes(2);
    });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(refreshBtn.disabled).toBe(false);
    });

    const reason = requiredValue(el.querySelector<HTMLTextAreaElement>('[data-testid="transfer-reason"]'));
    const checked = requiredValue(el.querySelector<HTMLInputElement>('[data-testid="transfer-confirm-check"]'));
    reason.value = 'Verified transfer';
    reason.dispatchEvent(new Event('input'));
    checked.checked = true;
    checked.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="transfer-approve"]')).click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[data-testid="transfer-sign-in"]')?.getAttribute('href'))
        .toContain('/auth/sign-in?returnTo=');
    });
  });
});
