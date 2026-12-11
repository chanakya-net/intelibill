/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import type { HttpEvent } from '@angular/common/http';
import { HttpContext, HttpErrorResponse, HttpEventType, HttpRequest, HttpResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import type { Observable } from 'rxjs';
import { Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { API_BASE_URL, AUTH_ENDPOINTS, MEMBERSHIP_ENDPOINTS, SHOP_ENDPOINTS } from '../auth/auth.constants';
import { AuthService } from '../auth/auth.service';
import { ScopeMismatchError, StaleScopeError, scopedRequestContext } from '../context/scoped-request';
import { ShopContextService } from '../context/shop-context.service';
import { AppReloadService } from '../services/app-reload.service';
import { authInterceptor } from './auth.interceptor';
import { requiredValue } from '../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('authInterceptor', () => {
  const sessionSignal = signal<{ activeShopId: string | null; user?: { id: string } } | null>(null);
  const mockAuthService = {
    getAccessToken: vi.fn<() => string | null>(),
    hasRefreshToken: vi.fn<() => boolean>(),
    refreshAccessToken: vi.fn(),
    clearSession: vi.fn(),
    applyAuthResult: vi.fn(),
    session: sessionSignal,
  };

  const mockRouter = { navigateByUrl: vi.fn().mockResolvedValue(true) };

  beforeEach(() => {
    mockAuthService.getAccessToken.mockReset();
    mockAuthService.hasRefreshToken.mockReset();
    mockAuthService.refreshAccessToken.mockReset();
    mockAuthService.clearSession.mockReset();
    mockRouter.navigateByUrl.mockReset();
    sessionSignal.set(null);

    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: mockAuthService },
        { provide: Router, useValue: mockRouter },
        { provide: AppReloadService, useValue: { restartAtAppRoot: vi.fn() } },
      ],
    });
  });

  function runInterceptor(req: HttpRequest<unknown>, nextFn: (r: HttpRequest<unknown>) => Observable<HttpEvent<unknown>>) {
    return TestBed.runInInjectionContext(() => authInterceptor(req, nextFn as Parameters<typeof authInterceptor>[1]));
  }

  it('discards an absolute API response after the same owner loses access', () => {
    const context = TestBed.inject(ShopContextService);
    context.initialize({ userId: 'owner', shopId: 'absolute-api-shop' });
    const answer = new Subject<HttpEvent<unknown>>();
    const received = vi.fn();
    const url = new URL(`${API_BASE_URL}/shops`, document.baseURI).href;
    runInterceptor(new HttpRequest('GET', url), () => answer).subscribe(received);

    const previous = requiredValue(context.scope());
    context.setDataRestricted(previous, true);
    answer.next(new HttpResponse({ body: { id: 'protected' } }));
    answer.complete();

    expect(received).not.toHaveBeenCalled();
    context.setDataRestricted(requiredValue(context.scope()), false);
  });

  it('keeps a dispatched owner-bound result unknown after an enforced security refusal', () => {
    const owner = { userId: 'owner', shopId: 'owner-bound-shop' };
    const context = TestBed.inject(ShopContextService);
    context.initialize(owner);
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    const failure = vi.fn();
    const request = new HttpRequest('POST', `${API_BASE_URL}/customers/id/payments`, {},
      { context: scopedRequestContext(owner) });

    runInterceptor(request, () => throwError(() => new HttpErrorResponse({
      status: 403, error: { code: 'Licence.SecuritySuspended' },
    }))).subscribe({ error: failure });

    expect(failure).toHaveBeenCalledWith(expect.any(StaleScopeError));
    expect(context.dataRestricted()).toBe(true);
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    context.setDataRestricted(requiredValue(context.scope()), false);
  });

  it('does not invalidate the active shop for an explicitly targeted shop refusal', () => {
    const context = TestBed.inject(ShopContextService);
    context.initialize({ userId: 'owner', shopId: 'shop-a' });
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    const failed = vi.fn();
    const url = new URL(`${API_BASE_URL}/shops/shop-b/setup?mode=history`, document.baseURI).href;
    const error = new HttpErrorResponse({ status: 403, error: { code: 'Licence.SecuritySuspended' } });

    runInterceptor(new HttpRequest('GET', url), () => throwError(() => error)).subscribe({ error: failed });

    expect(failed).toHaveBeenCalledWith(error);
    expect(context.dataRestricted()).toBe(false);
  });

  it('delivers an invitation refusal to its caller and keeps the active shop history', () => {
    const context = TestBed.inject(ShopContextService);
    const owner = { userId: 'owner', shopId: 'invitation-active-shop' };
    context.initialize(owner);
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    const epoch = context.epoch();
    const history = new Subject<HttpEvent<unknown>>();
    const received = vi.fn();
    runInterceptor(new HttpRequest('GET', `${API_BASE_URL}/sales`), () => history).subscribe(received);

    const refusal = new HttpErrorResponse({ status: 403, error: { code: 'Licence.SecuritySuspended' } });
    const failed = vi.fn();
    const invitation = new HttpRequest('POST', `${API_BASE_URL}/invitations/shop-b-offer/accept`, {});
    runInterceptor(invitation, () => throwError(() => refusal)).subscribe({ error: failed });

    const response = new HttpResponse({ body: { invoiceNumber: 'A/0001' } });
    history.next(response);
    expect(failed).toHaveBeenCalledWith(refusal);
    expect(context.epoch()).toBe(epoch);
    expect(context.dataRestricted()).toBe(false);
    expect(received).toHaveBeenCalledWith(response);
  });

  it.each([true, false])('observes feature trading authority immediately when enforced=%s', enforced => {
    const context = TestBed.inject(ShopContextService);
    const owner = { userId: 'owner', shopId: `feature-authority-shop-${enforced}` };
    context.initialize(owner);
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    const epoch = context.epoch();
    const history = new Subject<HttpEvent<unknown>>();
    const received = vi.fn();
    runInterceptor(new HttpRequest('GET', `${API_BASE_URL}/sales`), () => history).subscribe(received);

    const refusal = new HttpErrorResponse({ status: 403, error: { code: 'Licence.SecuritySuspended', enforced } });
    const failed = vi.fn();
    const request = new HttpRequest('GET', `${API_BASE_URL}/licensing/shops/${owner.shopId}/trading-authority`);
    runInterceptor(request, () => throwError(() => refusal)).subscribe({ error: failed });

    history.next(new HttpResponse({ body: { invoiceNumber: 'A/0001' } }));
    expect(failed).toHaveBeenCalledWith(refusal);
    expect(context.epoch()).toBe(epoch + Number(enforced));
    expect(context.dataRestricted()).toBe(enforced);
    expect(received).toHaveBeenCalledTimes(enforced ? 0 : 1);
  });

  it('rejects an old Blob refusal after its shop epoch changes', async () => {
    const context = TestBed.inject(ShopContextService);
    context.initialize({ userId: 'owner', shopId: 'shop-a' });
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    let decode!: (body: string) => void;
    const blob = new Blob([], { type: 'application/problem+json' });
    Object.defineProperty(blob, 'text', { value: () => new Promise<string>((resolve) => {
      decode = resolve;
    }) });

    const completed = new Promise<void>((resolve, reject) => {
      runInterceptor(new HttpRequest('GET', `${API_BASE_URL}/exports/sales`), () =>
        throwError(() => new HttpErrorResponse({ status: 403, error: blob })))
        .subscribe({ complete: resolve, error: reject });
    });
    context.transition({ userId: 'owner', shopId: 'shop-b' }, 'scope', () => undefined);
    decode(JSON.stringify({ code: 'Licence.SecuritySuspended' }));
    await completed;

    expect(context.dataRestricted()).toBe(false);
  });

  it('adds Authorization header when access token is present', () => {
    mockAuthService.getAccessToken.mockReturnValue('test-token');

    const req = new HttpRequest('GET', `${API_BASE_URL}/data`);
    let capturedReq: HttpRequest<unknown> | undefined;

    const next = (r: HttpRequest<unknown>): Observable<HttpEvent<unknown>> => {
      capturedReq = r;
      return of(new HttpResponse({ status: 200 }));
    };

    runInterceptor(req, next).subscribe();

    expect(capturedReq?.headers.get('Authorization')).toBe('Bearer test-token');
  });

  it('does not add Authorization header when no access token', () => {
    mockAuthService.getAccessToken.mockReturnValue(null);

    const req = new HttpRequest('GET', `${API_BASE_URL}/data`);
    let capturedReq: HttpRequest<unknown> | undefined;

    const next = (r: HttpRequest<unknown>): Observable<HttpEvent<unknown>> => {
      capturedReq = r;
      return of(new HttpResponse({ status: 200 }));
    };

    runInterceptor(req, next).subscribe();

    expect(capturedReq?.headers.has('Authorization')).toBe(false);
  });

  describe('credential scope', () => {
    it.each(['assets/i18n/hi-IN.json', '/assets/i18n/en-IN.json', 'https://cdn.example.com/logo.png'])(
      'does_not_send_token_to_non_api_resources: %s goes out exactly as asked',
      (url) => {
        mockAuthService.getAccessToken.mockReturnValue('test-token');
        const req = new HttpRequest('GET', url);
        let capturedReq: HttpRequest<unknown> | undefined;

        runInterceptor(req, (r) => {
          capturedReq = r;
          return of(new HttpResponse({ status: 200 }));
        }).subscribe();

        expect(capturedReq).toBe(req);
        expect(capturedReq?.headers.has('Authorization')).toBe(false);
        expect(capturedReq?.headers.has('ngsw-bypass')).toBe(false);
      },
    );

    it('non_api_401_does_not_refresh: a refusal from elsewhere says nothing about this session', () => {
      mockAuthService.getAccessToken.mockReturnValue('test-token');
      mockAuthService.hasRefreshToken.mockReturnValue(true);
      let failed: HttpErrorResponse | undefined;

      runInterceptor(new HttpRequest('GET', 'https://cdn.example.com/private.png'), () =>
        throwError(() => new HttpErrorResponse({ status: 401 })),
      ).subscribe({ error: (error: HttpErrorResponse) => (failed = error) });

      expect(failed?.status).toBe(401);
      expect(mockAuthService.refreshAccessToken).not.toHaveBeenCalled();
      expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    });

    it('cross_origin_api_gets_no_bypass_header: the development API is not on the page origin', () => {
      mockAuthService.getAccessToken.mockReturnValue('test-token');
      let capturedReq: HttpRequest<unknown> | undefined;

      runInterceptor(new HttpRequest('GET', `${API_BASE_URL}/customers`), (r) => {
        capturedReq = r;
        return of(new HttpResponse({ status: 200 }));
      }).subscribe();

      expect(new URL(API_BASE_URL, document.baseURI).origin).not.toBe(location.origin);
      expect(capturedReq?.headers.get('Authorization')).toBe('Bearer test-token');
      expect(capturedReq?.headers.has('ngsw-bypass')).toBe(false);
    });
  });

  it('does not trigger refresh or redirect for reset-password confirmation 401 responses', () => {
    mockAuthService.getAccessToken.mockReturnValue('test-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);

    const req = new HttpRequest('POST', AUTH_ENDPOINTS.confirmPasswordReset, {
      email: 'user@example.com',
      token: 'token-123',
      newPassword: 'Password123!',
    });

    let capturedError: HttpErrorResponse | undefined;
    const next = () =>
      throwError(
        () =>
          new HttpErrorResponse({
            status: 401,
            url: AUTH_ENDPOINTS.confirmPasswordReset,
          }),
      );

    runInterceptor(req, next).subscribe({
      error: (error) => {
        capturedError = error;
      },
    });

    expect(capturedError?.status).toBe(401);
    expect(mockAuthService.refreshAccessToken).not.toHaveBeenCalled();
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    expect(mockRouter.navigateByUrl).not.toHaveBeenCalled();
  });

  it('sends public invitation onboarding requests without Bearer token and never refreshes on 401', () => {
    mockAuthService.getAccessToken.mockReturnValue('existing-user-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);

    const endpoints = [
      MEMBERSHIP_ENDPOINTS.invitationOnboardingContext('inv-1'),
      MEMBERSHIP_ENDPOINTS.completeInvitationOnboarding('inv-1'),
    ];

    for (const url of endpoints) {
      let capturedReq: HttpRequest<unknown> | undefined;
      let capturedError: HttpErrorResponse | undefined;

      runInterceptor(new HttpRequest('POST', url, { token: 'SECRET' }), (r) => {
        capturedReq = r;
        return throwError(() => new HttpErrorResponse({ status: 401, url }));
      }).subscribe({ error: (error: HttpErrorResponse) => (capturedError = error) });

      expect(capturedReq?.headers.has('Authorization')).toBe(false);
      expect(capturedError?.status).toBe(401);
    }

    expect(mockAuthService.refreshAccessToken).not.toHaveBeenCalled();
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    expect(mockRouter.navigateByUrl).not.toHaveBeenCalled();
  });

  it('replays a request after refresh when the session stays in the same shop', () => {
    mockAuthService.getAccessToken.mockReturnValue('expired-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);
    sessionSignal.set({ activeShopId: 'shop-a' });
    mockAuthService.refreshAccessToken.mockImplementation(() => {
      sessionSignal.set({ activeShopId: 'shop-a' });
      return of({ accessToken: 'renewed-token', activeShopId: 'shop-a' });
    });

    const attempts: (string | null)[] = [];
    const next = (request: HttpRequest<unknown>): Observable<HttpEvent<unknown>> => {
      attempts.push(request.headers.get('Authorization'));
      return attempts.length === 1
        ? throwError(() => new HttpErrorResponse({ status: 401 }))
        : of(new HttpResponse({ status: 200 }));
    };

    let status: number | undefined;
    runInterceptor(new HttpRequest('POST', `${API_BASE_URL}/sales`, {}), next).subscribe({
      next: (event) => {
        if (event instanceof HttpResponse) {
          status = event.status;
        }
      },
    });

    expect(status).toBe(200);
    expect(attempts).toEqual(['Bearer expired-token', 'Bearer renewed-token']);
  });

  it('reports a business refusal answered to the replay without ending the renewed session', () => {
    mockAuthService.getAccessToken.mockReturnValue('expired-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);
    sessionSignal.set({ activeShopId: null, user: { id: 'user-1' } });
    mockAuthService.refreshAccessToken.mockImplementation(() =>
      of({ accessToken: 'renewed-token', activeShopId: null, user: { id: 'user-1' } }));

    let attempts = 0;
    const next = (): Observable<HttpEvent<unknown>> => {
      attempts++;
      return attempts === 1
        ? throwError(() => new HttpErrorResponse({ status: 401 }))
        : throwError(() => new HttpErrorResponse({ status: 409, error: { code: 'Licence.MemberCapacityReached' } }));
    };

    let failed: HttpErrorResponse | undefined;
    runInterceptor(new HttpRequest('POST', `${API_BASE_URL}/invitations/offer-1/accept`, {}), next).subscribe({
      error: (error: HttpErrorResponse) => (failed = error),
    });

    // The renewal succeeded; the refusal is the replay's own answer and reaches the page as is.
    expect(attempts).toBe(2);
    expect(failed?.status).toBe(409);
    expect(failed?.error).toEqual({ code: 'Licence.MemberCapacityReached' });
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    expect(mockRouter.navigateByUrl).not.toHaveBeenCalled();
  });

  it('still ends the session when the replay is refused authentication again', () => {
    mockAuthService.getAccessToken.mockReturnValue('expired-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);
    sessionSignal.set({ activeShopId: 'shop-a', user: { id: 'user-1' } });
    mockAuthService.refreshAccessToken.mockImplementation(() =>
      of({ accessToken: 'renewed-token', activeShopId: 'shop-a', user: { id: 'user-1' } }));

    const next = (): Observable<HttpEvent<unknown>> => throwError(() => new HttpErrorResponse({ status: 401 }));

    let failed: HttpErrorResponse | undefined;
    runInterceptor(new HttpRequest('POST', `${API_BASE_URL}/sales`, {}), next).subscribe({
      error: (error: HttpErrorResponse) => (failed = error),
    });

    expect(failed?.status).toBe(401);
    expect(mockAuthService.clearSession).toHaveBeenCalledTimes(1);
    expect(mockRouter.navigateByUrl).toHaveBeenCalledWith('/login');
  });

  it('does not replay a request when refresh moved the session to another shop', () => {
    mockAuthService.getAccessToken.mockReturnValue('suspended-shop-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);
    sessionSignal.set({ activeShopId: 'shop-a' });
    // Shop A suspended this membership mid-request, so renewal comes back scoped to shop B.
    mockAuthService.refreshAccessToken.mockImplementation(() => {
      sessionSignal.set({ activeShopId: 'shop-b' });
      return of({ accessToken: 'shop-b-token', activeShopId: 'shop-b' });
    });

    let attempts = 0;
    const next = (): Observable<HttpEvent<unknown>> => {
      attempts++;
      return throwError(() => new HttpErrorResponse({ status: 401 }));
    };

    let failed: HttpErrorResponse | undefined;
    runInterceptor(new HttpRequest('POST', `${API_BASE_URL}/sales`, { total: 500 }), next).subscribe({
      error: (error: HttpErrorResponse) => (failed = error),
    });

    // One attempt only: the sale must not be committed against shop B.
    expect(attempts).toBe(1);
    expect(failed?.status).toBe(401);
    // The renewed session is valid in shop B; ending it would sign every tab out.
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
    expect(mockRouter.navigateByUrl).not.toHaveBeenCalled();
  });

  it('does not replay a request as another account when the tab switched user during the renewal', () => {
    mockAuthService.getAccessToken.mockReturnValue('expired-token');
    mockAuthService.hasRefreshToken.mockReturnValue(true);
    sessionSignal.set({ activeShopId: 'shop-a', user: { id: 'user-1' } });
    // While the renewal waited, this browser signed user-1 out and user-2 in, in the same shop.
    mockAuthService.refreshAccessToken.mockImplementation(() => {
      sessionSignal.set({ activeShopId: 'shop-a', user: { id: 'user-2' } });
      return of({ accessToken: 'user-2-token', activeShopId: 'shop-a', user: { id: 'user-2' } });
    });

    let attempts = 0;
    const next = (): Observable<HttpEvent<unknown>> => {
      attempts++;
      return throwError(() => new HttpErrorResponse({ status: 401 }));
    };

    let failed: HttpErrorResponse | undefined;
    runInterceptor(new HttpRequest('POST', `${API_BASE_URL}/sales`, { total: 500 }), next).subscribe({
      error: (error: HttpErrorResponse) => (failed = error),
    });

    expect(attempts).toBe(1);
    expect(failed?.status).toBe(401);
    expect(mockAuthService.clearSession).not.toHaveBeenCalled();
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('scope changes', () => {
    const CUSTOMERS_URL = `${API_BASE_URL}/customers`;
    const SALES_URL = `${API_BASE_URL}/sales`;
    const shopA = { userId: 'user-1', shopId: 'shop-a' };
    const shopB = { userId: 'user-1', shopId: 'shop-b' };

    function enterShopA(): ShopContextService {
      mockAuthService.getAccessToken.mockReturnValue('shop-a-token');
      const context = TestBed.inject(ShopContextService);
      context.initialize(shopA);
      return context;
    }

    function pendingAnswer(): { next: () => Observable<HttpEvent<unknown>>; answer: Subject<HttpEvent<unknown>>; sent: () => number } {
      const answer = new Subject<HttpEvent<unknown>>();
      let sent = 0;
      return {
        answer,
        sent: () => sent,
        next: () => {
          sent++;
          return answer.asObservable();
        },
      };
    }

    it('old_response_is_ignored: an answer for the shop that was left never reaches the new scope', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      const values: unknown[] = [];
      let completed = false;
      let failed: unknown;

      runInterceptor(new HttpRequest('GET', CUSTOMERS_URL), pending.next).subscribe({
        next: (event) => values.push(event),
        error: (error: unknown) => (failed = error),
        complete: () => (completed = true),
      });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.next(new HttpResponse({ status: 200, body: [{ customerId: 'customer-of-shop-a' }] }));
      pending.answer.complete();

      expect(values.filter((event) => (event as HttpEvent<unknown>).type === HttpEventType.Response)).toEqual([]);
      expect(failed).toBeUndefined();
      expect(completed).toBe(true);
    });

    it('drops a failure for the shop that was left instead of reporting it in the new scope', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      let failed: unknown;

      runInterceptor(new HttpRequest('GET', CUSTOMERS_URL), pending.next).subscribe({
        error: (error: unknown) => (failed = error),
      });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.error(new HttpErrorResponse({ status: 500 }));

      expect(failed).toBeUndefined();
    });

    it('reports a late answer to an owner-bound write as stale so its owner can keep the outcome', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      let failed: unknown;

      runInterceptor(
        new HttpRequest('POST', SALES_URL, {}, { context: scopedRequestContext(shopA) }),
        pending.next,
      ).subscribe({ error: (error: unknown) => (failed = error) });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.next(new HttpResponse({ status: 201, body: { saleId: 'sale-1' } }));

      expect(failed).toBeInstanceOf(StaleScopeError);
    });

    it('owner_bound_request_is_refused_under_another_scope: never sends shop A work with shop B credentials', () => {
      const context = enterShopA();
      context.transition(shopB, 'scope', () => undefined);
      const pending = pendingAnswer();
      let failed: unknown;

      runInterceptor(
        new HttpRequest('POST', SALES_URL, {}, { context: scopedRequestContext(shopA, new HttpContext()) }),
        pending.next,
      ).subscribe({ error: (error: unknown) => (failed = error) });

      expect(pending.sent()).toBe(0);
      expect(failed).toBeInstanceOf(ScopeMismatchError);
    });

    it('lets an answer that installs a scope through, to be judged where it is installed', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      const values: HttpEvent<unknown>[] = [];

      runInterceptor(new HttpRequest('POST', SHOP_ENDPOINTS.switch, { shopId: 'shop-c' }), pending.next).subscribe({
        next: (event) => values.push(event),
      });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.next(new HttpResponse({ status: 200, body: {} }));

      expect(values).toHaveLength(1);
    });

    it('treats invitation onboarding completion as session-installing across scope transitions', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      const values: HttpEvent<unknown>[] = [];

      runInterceptor(
        new HttpRequest('POST', MEMBERSHIP_ENDPOINTS.completeInvitationOnboarding('inv-1'), {
          token: 'SECRET',
          password: 'NewPassword123!',
        }),
        pending.next,
      ).subscribe({
        next: (event) => values.push(event),
      });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.next(new HttpResponse({ status: 200, body: { accessToken: 'new-token' } }));

      expect(values).toHaveLength(1);
    });

    it('neither renews nor clears the session for a 401 answered to a scope the tab already left', () => {
      const context = enterShopA();
      mockAuthService.hasRefreshToken.mockReturnValue(true);
      const pending = pendingAnswer();
      let failed: unknown;

      runInterceptor(new HttpRequest('GET', CUSTOMERS_URL), pending.next).subscribe({
        error: (error: unknown) => (failed = error),
      });
      context.transition(shopB, 'scope', () => undefined);
      pending.answer.error(new HttpErrorResponse({ status: 401 }));

      expect(mockAuthService.refreshAccessToken).not.toHaveBeenCalled();
      expect(mockAuthService.clearSession).not.toHaveBeenCalled();
      expect(failed).toBeUndefined();
    });

    it('leaves static assets alone, whatever the scope did meanwhile', () => {
      const context = enterShopA();
      const pending = pendingAnswer();
      const values: HttpEvent<unknown>[] = [];

      runInterceptor(new HttpRequest('GET', 'assets/i18n/hi-IN.json'), pending.next).subscribe({
        next: (event) => values.push(event),
      });
      context.transition(shopB, 'cross-tab', () => undefined);
      pending.answer.next(new HttpResponse({ status: 200, body: {} }));

      expect(values).toHaveLength(1);
    });

    it('answers normally while the scope stays the same', () => {
      enterShopA();
      const pending = pendingAnswer();
      const values: HttpEvent<unknown>[] = [];

      runInterceptor(
        new HttpRequest('POST', SALES_URL, {}, { context: scopedRequestContext(shopA) }),
        pending.next,
      ).subscribe({ next: (event) => values.push(event) });
      pending.answer.next(new HttpResponse({ status: 201, body: { saleId: 'sale-1' } }));

      expect(values).toHaveLength(1);
      expect(pending.sent()).toBe(1);
    });
  });
});
