import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AdminSessionService } from '../auth/admin-session.service';
import { ReopeningApi, type ReopeningImpact } from './reopening-api.service';
import { InvalidReopeningInput, ReopeningDrafts, type PendingReopening } from './reopening-drafts';
import { ReopeningReviewComponent } from './reopening-review.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const account = 'a0000000-0000-4000-8000-000000000000';
const closureId = 'b0000000-0000-4000-8000-000000000000';
const shopId = 'c0000000-0000-4000-8000-000000000000';
const ownerId = 'd0000000-0000-4000-8000-000000000000';
const at = '2026-11-21T04:00:00Z';

async function render(capabilities = ['licensing-manager'], coverageAdequate = true, waitForShop = true) {
  const impact: ReopeningImpact = {
    closureId, shopId, shopName: 'Lake Shop', closedAt: at, version: 1, impactDigest: 'a'.repeat(64),
    ownerConsents: [{ reference: 'REVIEW-898', displayName: 'Lake Owner', consentedAt: at }],
    coverage: null, coverageAdequate, otherActiveClosures: 0, survivingSuspension: null,
  };
  const preview = vi.fn(() => of(impact));
  const save = vi.fn(() => of({ id: closureId, closureId, shopId, reopenedAt: at }));
  const list = vi.fn(() => of([{ id: closureId, scope: 'Shop', savedAt: at, shops: [{ shopId, shopName: 'Lake Shop' }] }]));
  const claim = vi.fn(async (draft: PendingReopening) => draft);
  const query = new BehaviorSubject(convertToParamMap({ account }));
  TestBed.configureTestingModule({ imports: [adminTestI18n()], providers: [
    provideRouter([]),
    { provide: ActivatedRoute, useValue: { queryParamMap: query.asObservable(), snapshot: { queryParamMap: query.value } } },
    { provide: AdminSessionService, useValue: {
      state: signal('authenticated'), capabilities: signal(capabilities), adminId: signal(ownerId), sessionId: signal('session'),
    } },
    { provide: ReopeningApi, useValue: { list, preview, save } },
    { provide: ReopeningDrafts, useValue: { read: async () => null, claim, clear: async () => {} } },
  ] });
  const fixture = TestBed.createComponent(ReopeningReviewComponent);
  const page: HTMLElement = fixture.nativeElement;
  const update = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const input = (id: string, value: string) => {
    const field = requiredValue(page.querySelector<HTMLInputElement>(`#reopening-${id}`));
    field.value = value;
    field.dispatchEvent(new Event(field.tagName === 'SELECT' ? 'change' : 'input'));
    fixture.detectChanges();
  };
  const button = (text: string) => [...page.querySelectorAll('button')].find(item => item.textContent?.trim() === text);
  await update();
  if (waitForShop) {
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(page.textContent).toContain('Lake Shop');
    });
  }
  const until = (assert: () => void) => vi.waitFor(() => {
    fixture.detectChanges();
    assert();
  });
  return { page, preview, save, claim, list, query, input, button, update, until };
}

async function review(evidence: string) {
  const view = await render();
  await view.until(() => expect(view.button('Review reopening')?.disabled).toBe(false));
  requiredValue(view.button('Review reopening')).click();
  await view.until(() => expect(view.button('Confirm reopening')).toBeDefined());
  view.input('reason', 'Coverage reviewed');


  view.input('reference', 'REVIEW-898');
  view.input('evidence', evidence);
  requiredValue(view.page.querySelector<HTMLInputElement>('input[type="checkbox"]')).click();
  await view.update();
  return { ...view, confirm: requiredValue(view.button('Confirm reopening')) };
}

afterEach(() => TestBed.resetTestingModule());

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('shop reopening review', () => {
  it('requires explicit consent evidence and stores the exact scoped operation before sending', async () => {
    const view = await render();
    await view.until(() => expect(view.button('Review reopening')?.disabled).toBe(false));
    requiredValue(view.button('Review reopening')).click();
    await view.until(() => expect(view.button('Confirm reopening')).toBeDefined());
    const confirm = requiredValue(view.button('Confirm reopening'));
    expect(confirm.disabled).toBe(true);
    view.input('reason', 'Coverage reviewed');


    view.input('reference', 'REVIEW-898');
    view.input('evidence', 'The verified owner requested reopening of Lake Shop.');
    expect(confirm.disabled).toBe(true);
    requiredValue(view.page.querySelector<HTMLInputElement>('input[type="checkbox"]')).click();
    await view.update();
    expect(confirm.disabled).toBe(false);
    confirm.click();
    await view.until(() => expect(view.save).toHaveBeenCalledOnce());
    expect(view.claim).toHaveBeenCalledOnce();
    const draft = view.claim.mock.calls[0][0];
    expect(draft).toMatchObject({ accountId: account, closureId, shopId, command: {
      ownerConsentConfirmed: true,
      ownerConsentReference: 'REVIEW-898', expectedVersion: 1, impactDigest: 'a'.repeat(64),
    } });
    expect(view.save).toHaveBeenCalledWith(draft, draft.command, 'session');
    expect(view.claim.mock.invocationCallOrder[0]).toBeLessThan(view.save.mock.invocationCallOrder[0]);
  });

  it('lets the reviewer correct unsupported characters and confirm once in the same review', async () => {
    const view = await review('The verified owner\trequested reopening of Lake Shop.');
    expect(view.confirm.disabled).toBe(true);
    expect(view.page.textContent).toContain('Remove tabs and other control characters.');
    requiredValue(view.page.querySelector('form:not(.ib-panel)')).dispatchEvent(new Event('submit'));
    await view.update();
    expect(view.claim).not.toHaveBeenCalled();
    expect(view.page.textContent).not.toContain('The saved draft could not be verified.');

    view.input('evidence', 'The verified owner requested\nreopening of Lake Shop.');
    await view.update();
    expect(view.page.textContent).not.toContain('Remove tabs and other control characters.');
    expect(view.confirm.disabled).toBe(false);
    view.confirm.click();
    await view.until(() => expect(view.save).toHaveBeenCalledOnce());
    expect(view.claim).toHaveBeenCalledOnce();
    expect(view.claim.mock.calls[0][0].command.ownerConsentEvidence).toBe('The verified owner requested\nreopening of Lake Shop.');
  });

  it('keeps a refused new command editable instead of reporting a saved draft', async () => {
    const view = await review('The verified owner requested reopening of Lake Shop.');
    view.claim.mockRejectedValueOnce(new InvalidReopeningInput());
    view.confirm.click();
    await view.until(() => expect(view.page.textContent).toContain('Check the review fields, correct them and confirm again.'));
    expect(view.page.textContent).not.toContain('The saved draft could not be verified.');
    expect(view.save).not.toHaveBeenCalled();
    expect(view.confirm.disabled).toBe(false);
    view.confirm.click();
    await view.until(() => expect(view.save).toHaveBeenCalledOnce());
  });

  it('refuses a new command with unsupported text before it reaches IndexedDB', () => {
    const command = { operationKey: closureId, expectedVersion: 1, impactDigest: 'a'.repeat(64), reason: 'Reviewed',
      ownerConsentReference: 'REVIEW-898',
      ownerConsentEvidence: 'Owner\tcall', ownerConsentConfirmed: true };
    expect(() => new ReopeningDrafts().claim({ adminId: ownerId, accountId: account, closureId, shopId, command }))
      .toThrow(InvalidReopeningInput);
  });

  it('shows the coverage refusal and only offers review to Licensing Managers', async () => {
    const manager = await render(['licensing-manager'], false);
    await manager.until(() => expect(manager.button('Review reopening')?.disabled).toBe(false));
    requiredValue(manager.button('Review reopening')).click();
    await manager.until(() => expect(manager.page.textContent).toContain('Reopening requires active coverage other than a trial.'));
    expect(manager.button('Confirm reopening')).toBeUndefined();
    TestBed.resetTestingModule();

    const support = await render(['support']);
    expect(support.page.textContent).toContain('Lake Shop');
    expect(support.button('Review reopening')).toBeUndefined();
    expect(support.page.querySelector('a.adm-back-link')?.getAttribute('href')).toBe(`/accounts?account=${account}`);
    TestBed.resetTestingModule();

    const denied = await render(['security-administrator'], true, false);
    const alert = denied.page.querySelector('[data-testid="reopening-denied"]')?.textContent?.trim() ?? '';
    expect(alert).toContain('shop reopening');
    expect(alert).not.toContain('Account access status requires');
  });

  it('reacts to queryParamMap account changes without needing a full reload', async () => {
    const view = await render();
    const otherAccount = 'e0000000-0000-4000-8000-000000000000';
    view.query.next(convertToParamMap({ account: otherAccount }));
    await view.update();
    await view.until(() => expect(view.list).toHaveBeenLastCalledWith(otherAccount, 'session'));
  });
});
