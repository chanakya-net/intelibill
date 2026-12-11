import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AdminRefreshCoordinator } from '../../core/auth/admin-refresh-coordinator';
import { AdminSessionService } from './admin-session.service';
import { SignInPageComponent, safeSignInReturnTarget } from './sign-in-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

async function submitSignIn(queryParams: Record<string, string>) {
  const signIn = vi.fn().mockResolvedValue(undefined);
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } } },
      { provide: AdminRefreshCoordinator, useValue: { signIn } },
      { provide: AdminSessionService, useValue: { signOutNotice: signal(null), retrySignOut: vi.fn() } },
    ],
  });
  const router = TestBed.inject(Router);
  const navigateByUrl = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(SignInPageComponent);
  fixture.detectChanges();
  http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-token' });
  fixture.detectChanges();

  const el = fixture.nativeElement as HTMLElement;
  requiredValue(el.querySelector<HTMLInputElement>('#sign-in-email')).value = 'admin@example.test';
  requiredValue(el.querySelector<HTMLInputElement>('#sign-in-password')).value = 'secret-password';
  requiredValue(el.querySelector<HTMLInputElement>('#sign-in-otp')).value = '123456';
  requiredValue(el.querySelector('form')).dispatchEvent(new Event('submit'));
  await vi.waitFor(() => expect(signIn).toHaveBeenCalledOnce());
  await fixture.whenStable();
  http.verify();
  return { navigateByUrl, navigate, router };
}

describe('SignInPageComponent returnTo handling', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.restoreAllMocks();
  });

  it('validates only safe relative console paths for returnTo', () => {
    expect(safeSignInReturnTarget('/accounts/acc-1/coverage-exceptions')).toBe('/accounts/acc-1/coverage-exceptions');
    expect(safeSignInReturnTarget('/security/sessions')).toBe('/security/sessions');
    expect(safeSignInReturnTarget('  /accounts?account=acc-1&tab=devices  ')).toBe('/accounts?account=acc-1&tab=devices');
    expect(safeSignInReturnTarget(null)).toBeNull();
    expect(safeSignInReturnTarget('')).toBeNull();
    expect(safeSignInReturnTarget('https://evil.example/accounts')).toBeNull();
    expect(safeSignInReturnTarget('//evil.example/accounts')).toBeNull();
    expect(safeSignInReturnTarget('/\\evil.example')).toBeNull();
    expect(safeSignInReturnTarget('/auth/sign-in')).toBeNull();
    expect(safeSignInReturnTarget('/auth/recovery')).toBeNull();
    expect(safeSignInReturnTarget('/auth')).toBeNull();
    expect(safeSignInReturnTarget('javascript:alert(1)')).toBeNull();
  });

  it('navigates to safe returnTo and preserves the exception query parameter', async () => {
    const { navigateByUrl, router } = await submitSignIn({
      returnTo: '/accounts/acc-42/coverage-exceptions',
      exception: 'exc-99',
    });
    expect(navigateByUrl).toHaveBeenCalledOnce();
    const target = navigateByUrl.mock.calls[0]?.[0];
    expect(typeof target === 'string' ? target : router.serializeUrl(target)).toBe(
      '/accounts/acc-42/coverage-exceptions?exception=exc-99',
    );
  });

  it('rejects unsafe returnTo values and falls back to overview', async () => {
    const { navigateByUrl } = await submitSignIn({
      returnTo: '//evil.example/steal',
      exception: 'exc-99',
    });
    expect(navigateByUrl).toHaveBeenCalledWith('/');
  });

  it('rejects /auth/ returnTo targets to prevent redirect loops', async () => {
    const { navigateByUrl } = await submitSignIn({
      returnTo: '/auth/sign-in?foo=bar',
    });
    expect(navigateByUrl).toHaveBeenCalledWith('/');
  });

  it('continues to support existing billing deep-link query params', async () => {
    const { navigate } = await submitSignIn({
      invoiceAccount: 'acc-1',
      invoiceOrder: 'ord-2',
    });
    expect(navigate).toHaveBeenCalledWith(['/payments/documents'], {
      queryParams: { account: 'acc-1', order: 'ord-2' },
    });
  });
});
