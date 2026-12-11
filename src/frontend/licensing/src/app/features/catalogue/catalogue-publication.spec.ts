import { Location } from '@angular/common';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { type Observable, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { CatalogueApi, type TrialDraft } from './catalogue-api.service';
import { CataloguePublicationComponent } from './catalogue-publication.component';
import type { PreparedPublication } from './catalogue-publication.models';
import { requiredValue } from '../../../../tests/helpers/required-value';

const draft: TrialDraft = {
  versionId: 'fixture-trial',
  status: 'draft',
  versionNumber: 1,
  version: 4,
  durationDays: 14,
  activeMemberCap: 5,
  maxConcurrentTrialShops: 2,
  trialTermsVersion: 'trial-local-1',
  missing: [],
  complete: true,
  updatedAt: '2026-11-16T00:00:00Z',
};

function makeSnapshot(operationKey = ''): PreparedPublication {
  return {
    operationKey,
    planId: null,
    versionId: draft.versionId,
    expectedVersion: draft.version,
    snapshotHash: 'fixture-hash',
    reason: 'Local approval',
    publishedAt: null,
    snapshot: {
      versionId: draft.versionId,
      versionNumber: 1,
      durationDays: 14,
      activeMemberCap: 5,
      maxConcurrentTrialShops: 2,
      trialTermsVersion: 'trial-local-1',
      developmentFixture: true,
    },
  };
}

function render(key: string | null = null) {
  const snapshot = makeSnapshot(key ?? '');
  const replaceState = vi.fn();
  const api = {
    preparePublication: vi.fn((_target, { operationKey }) => {
      expect(replaceState).toHaveBeenLastCalledWith('/catalogue?publication=' + operationKey);
      return of({ ...snapshot, operationKey });
    }),
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the mock call signature and arity.
    confirmPublication: vi.fn((_prepared: PreparedPublication, _otp: string): Observable<PreparedPublication> =>
      throwError(() => new HttpErrorResponse({ status: 0 }))),
    recoverPublication: vi.fn((operationKey: string) =>
      of({ ...snapshot, operationKey, publishedAt: '2026-11-16T00:00:10Z' })),
  };
  TestBed.configureTestingModule({
    imports: [adminTestI18n()],
    providers: [
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(key ? { publication: key } : {}) } } },
      { provide: Location, useValue: { path: () => '/catalogue', replaceState } },
      { provide: CatalogueApi, useValue: api },
    ],
  });
  const view = TestBed.createComponent(CataloguePublicationComponent);
  view.componentRef.setInput('trial', draft);
  view.detectChanges();
  const page = view.nativeElement as HTMLElement;
  const button = (text: string) =>
    [...page.querySelectorAll('button')].find((candidate) => candidate.textContent?.trim() === text);
  const click = (text: string) => {
    const target = button(text);
    expect(target, `button "${text}" not found`).toBeDefined();
    requiredValue(target).click();
    view.detectChanges();
  };
  const otpInput = () => page.querySelector<HTMLInputElement>('#publication-otp');
  const enterOtp = (value: string) => {
    const input = requiredValue(otpInput());
    input.value = value;
    input.dispatchEvent(new Event('input'));
    view.detectChanges();
  };
  const prepare = () => {
    click('Review trial policy draft');
    requiredValue(page.querySelector<HTMLTextAreaElement>('textarea')).value = 'Local approval';
    requiredValue(page.querySelector('form')).dispatchEvent(new Event('submit', { cancelable: true }));
    view.detectChanges();
  };
  const approve = () => {
    requiredValue(page.querySelector<HTMLInputElement>('input[type="checkbox"]')).click();
    view.detectChanges();
  };
  return { api, page, view, snapshot, button, click, otpInput, enterOtp, prepare, approve };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CataloguePublicationComponent', () => {
  it('keeps Confirm publication disabled until both checkbox and a 6-digit numeric OTP are provided', () => {
    const { page, button, otpInput, enterOtp, prepare, approve } = render();
    prepare();
    const input = requiredValue(otpInput());
    expect(input.type).toBe('text');
    expect(input.inputMode).toBe('numeric');
    expect(input.autocomplete).toBe('one-time-code');
    expect(input.maxLength).toBe(6);
    expect(page.textContent).toContain('same authenticator app you use to sign in');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);

    approve();
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);

    enterOtp('12a34');
    expect(input.value).toBe('1234');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);

    enterOtp('123 4567');
    expect(input.value).toBe('123456');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(false);

    approve();
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);
  });

  it('submits the 6-digit OTP, clears it, and recovers after a lost response', () => {
    const { api, page, button, click, otpInput, enterOtp, prepare, approve } = render();
    prepare();
    expect(page.textContent).toContain('Development fixture');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);

    approve();
    enterOtp('654321');
    click('Confirm publication');

    const [prepared, otp] = api.confirmPublication.mock.calls[0];
    expect(prepared).toMatchObject({ snapshotHash: 'fixture-hash', expectedVersion: 4, versionId: draft.versionId });
    expect(otp).toBe('654321');
    expect(requiredValue(otpInput()).value).toBe('');
    expect(page.textContent).toContain('outcome is unconfirmed');
    expect(button('Close preview')).toBeUndefined();

    click('Check publication outcome');
    expect(api.recoverPublication).toHaveBeenCalledWith(prepared.operationKey);
    expect(page.textContent).toContain('Version published');
  });

  it('clears the OTP after successful confirmation', () => {
    const { api, page, click, enterOtp, prepare, approve } = render();
    api.confirmPublication.mockImplementationOnce((prepared: PreparedPublication) =>
      of({ ...prepared, publishedAt: '2026-11-16T00:00:10Z' }));
    prepare();
    approve();
    enterOtp('112233');
    click('Confirm publication');

    expect(api.confirmPublication).toHaveBeenCalledWith(expect.objectContaining({ snapshotHash: 'fixture-hash' }), '112233');
    expect(page.textContent).toContain('Version published');
  });

  it.each([
    { status: 400, code: 'Mfa.InvalidProof', expected: 'authenticator code was rejected or expired' },
    { status: 429, code: 'Mfa.Throttled', expected: 'Too many invalid authenticator attempts' },
    { status: 503, code: 'Mfa.KeyUnavailable', expected: 'Authenticator verification is temporarily unavailable' },
  ])('keeps prepared preview and allows immediate retry with a fresh code on $code', ({ status, code, expected }) => {
    const { api, page, button, click, otpInput, enterOtp, prepare, approve } = render();
    api.confirmPublication
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status, error: { code } })))
      .mockImplementationOnce((prepared: PreparedPublication) =>
        of({ ...prepared, publishedAt: '2026-11-16T00:00:10Z' }));

    prepare();
    approve();
    enterOtp('111111');
    click('Confirm publication');

    expect(page.textContent).toContain(expected);
    expect(page.querySelector('[data-testid="publication-snapshot"]')).not.toBeNull();
    expect(requiredValue(otpInput()).value).toBe('');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);
    expect(button('Close preview')).toBeDefined();

    enterOtp('222222');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(false);
    click('Confirm publication');

    expect(api.confirmPublication).toHaveBeenNthCalledWith(2, expect.anything(), '222222');
    expect(page.textContent).toContain('Version published');
  });

  it('shows sign-in guidance without wiping preview on Mfa.Unavailable', () => {
    const { api, page, button, click, enterOtp, prepare, approve } = render();
    api.confirmPublication.mockReturnValueOnce(
      throwError(() => new HttpErrorResponse({ status: 401, error: { code: 'Mfa.Unavailable' } })),
    );
    prepare();
    approve();
    enterOtp('123456');
    click('Confirm publication');

    expect(page.textContent).toContain('authenticator is not active');
    expect(page.querySelector('[data-testid="publication-snapshot"]')).not.toBeNull();
    const signInLink = page.querySelector<HTMLAnchorElement>('a[href^="/auth/sign-in"]');
    expect(signInLink).not.toBeNull();
    expect(signInLink?.getAttribute('target')).toBeNull();
    expect(signInLink?.getAttribute('href')).toContain('returnTo=%2Fcatalogue%3Fpublication%3D');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);
  });

  it('recovers the URL operation on reload', () => {
    const { api, page } = render('existing-operation-key');
    expect(api.recoverPublication).toHaveBeenCalledWith('existing-operation-key');
    expect(page.textContent).toContain('Version published');
  });

  it('locks a stale preview against confirmation', () => {
    const { api, page, button, click, enterOtp, prepare, approve } = render();
    api.confirmPublication.mockReturnValueOnce(throwError(() =>
      new HttpErrorResponse({ status: 409, error: { code: 'Catalogue.PublicationConflict' } })));
    prepare();
    approve();
    enterOtp('123456');
    click('Confirm publication');
    expect(requiredValue(button('Confirm publication')).disabled).toBe(true);
    expect(page.textContent).toContain('prepared terms changed');
  });

  it('clears protected terms when recovery loses the Licensing Manager grant', () => {
    const { api, page, click, prepare } = render();
    prepare();
    api.recoverPublication.mockReturnValueOnce(throwError(() =>
      new HttpErrorResponse({ status: 403, error: { code: 'Catalogue.AccessDenied' } })));
    click('Check publication outcome');
    expect(page.textContent).toContain('Catalogue access could not be confirmed.');
    expect(page.querySelector('[data-testid="publication-snapshot"]')).toBeNull();
  });
});

describe('CatalogueApi.confirmPublication', () => {
  it('posts otp alongside operationKey, expectedVersion, snapshotHash and confirmed', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(CatalogueApi);
    const http = TestBed.inject(HttpTestingController);
    const prepared = makeSnapshot('op-123');
    let result: PreparedPublication | undefined;

    api.confirmPublication(prepared, '654321').subscribe((value) => {
      result = value;
    });

    const contextReq = http.expectOne('/api/admin/auth/sign-in/context');
    contextReq.flush({ requestToken: 'csrf-token' });

    const publishReq = http.expectOne('/api/admin/trial-policy/versions/fixture-trial/publish');
    expect(publishReq.request.method).toBe('POST');
    expect(publishReq.request.headers.get('X-Admin-CSRF')).toBe('csrf-token');
    expect(publishReq.request.body).toEqual({
      operationKey: 'op-123',
      expectedVersion: 4,
      snapshotHash: 'fixture-hash',
      confirmed: true,
      otp: '654321',
    });
    publishReq.flush({ ...prepared, publishedAt: '2026-11-16T00:00:10Z' });
    expect(result?.publishedAt).toBe('2026-11-16T00:00:10Z');
    http.verify();
  });
});
