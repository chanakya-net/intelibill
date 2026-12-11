import { TestBed } from '@angular/core/testing';
import type { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { Router } from '@angular/router';
import type { Observable } from 'rxjs';
import { firstValueFrom, of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { IdentityFlowService } from '../auth/identity-flow.service';
import { AuthService } from '../auth/auth.service';
import { authGuard } from './auth.guard';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('authGuard', () => {
  const authService = {
    isAuthenticated: vi.fn(),
    bootstrapSessionWithStatus: vi.fn(),
    canUseOfflineSalesAuthGrace: vi.fn(),
  };

  const urlTree = { redirected: true } as unknown;
  const router = {
    createUrlTree: vi.fn<Router['createUrlTree']>().mockReturnValue(urlTree as never),
    parseUrl: vi.fn<Router['parseUrl']>((url: string) => ({ toString: () => url } as never)),
  };

  function runGuard(routeData?: Record<string, unknown>, url = '/sales/new'): Promise<boolean | unknown> {
    const route = { data: routeData ?? {} } as ActivatedRouteSnapshot;
    const state = { url } as RouterStateSnapshot;

    return TestBed.runInInjectionContext(async () => {
      const result = authGuard(route, state);
      if (typeof result === 'boolean') {
        return result;
      }
      if (result && typeof (result as { then?: unknown }).then === 'function') {
        return result;
      }

      return firstValueFrom(result as Observable<unknown>);
    });
  }

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: authService },
        { provide: Router, useValue: router },
      ],
    });

    authService.isAuthenticated.mockReset();
    authService.bootstrapSessionWithStatus.mockReset();
    authService.canUseOfflineSalesAuthGrace.mockReset();
    router.createUrlTree.mockClear();
    router.parseUrl.mockClear();
  });

  it('returns to the shared coverage target after authenticating in the same tab', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('SIGNED_OUT'));
    const path = '/billing/share/shop/11111111-1111-4111-8111-111111111111';

    await expect(runGuard({}, path)).resolves.toBe(urlTree);
    const flow = TestBed.inject(IdentityFlowService);
    expect(flow.afterSignIn()).toBe(path);
    expect(flow.afterSignIn()).toBe('/');
  });

  it.each([
    '//outside.example/billing/share/shop/11111111-1111-4111-8111-111111111111',
    'https://outside.example/billing/share/shop/11111111-1111-4111-8111-111111111111',
    '/billing/share/admin/11111111-1111-4111-8111-111111111111',
    '/billing/share/shop/%2F%2Foutside.example',
    '/billing/share/account/11111111-1111-4111-8111-111111111111?next=//outside.example',
    '/sales/new',
  ])('drops an arbitrary sign-in destination %s', async (path) => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('SIGNED_OUT'));

    await expect(runGuard({}, path)).resolves.toBe(urlTree);
    expect(TestBed.inject(IdentityFlowService).afterSignIn()).toBe('/');
  });

  it('allows when user is already authenticated', async () => {
    authService.isAuthenticated.mockReturnValue(true);

    await expect(runGuard()).resolves.toBe(true);
    expect(authService.bootstrapSessionWithStatus).not.toHaveBeenCalled();
  });

  it('allows sales route when API is unreachable and offline grace is eligible', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('API_UNREACHABLE'));
    authService.canUseOfflineSalesAuthGrace.mockResolvedValue(true);

    await expect(runGuard({ allowOfflineSalesGrace: true })).resolves.toBe(true);
  });

  it('blocks sales route when API is unreachable but offline grace is not eligible', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('API_UNREACHABLE'));
    authService.canUseOfflineSalesAuthGrace.mockResolvedValue(false);

    await expect(runGuard({ allowOfflineSalesGrace: true })).resolves.toBe(urlTree);
    expect(router.createUrlTree).toHaveBeenCalledWith(['/login']);
  });

  it('blocks non-sales protected routes when API is unreachable', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('API_UNREACHABLE'));

    await expect(runGuard({}, '/dashboard')).resolves.toBe(urlTree);
    expect(authService.canUseOfflineSalesAuthGrace).not.toHaveBeenCalled();
    expect(router.createUrlTree).toHaveBeenCalledWith(['/login']);
  });

  it('allows configured offline-grace paths on parent protected route', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('API_UNREACHABLE'));
    authService.canUseOfflineSalesAuthGrace.mockResolvedValue(true);

    await expect(
      runGuard({ allowOfflineSalesGracePaths: ['/sales/new'] }, '/sales/new')
    ).resolves.toBe(true);
  });

  it('uses normal auth success when API is reachable', async () => {
    authService.isAuthenticated.mockReturnValue(false);
    authService.bootstrapSessionWithStatus.mockReturnValue(of('READY'));

    await expect(runGuard({ allowOfflineSalesGrace: true })).resolves.toBe(true);
    expect(authService.canUseOfflineSalesAuthGrace).not.toHaveBeenCalled();
  });
});
