import { Location } from '@angular/common';
import { provideLocationMocks } from '@angular/common/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { restoreAdminBrowserCoordination, stubAdminBrowserCoordination } from '../../core/auth/admin-browser-coordination.testing';
import en from '../../../assets/i18n/en-IN.json';
import { appConfig } from '../../app.config';
import { requiredValue } from '../../../../tests/helpers/required-value';

const context = '/api/admin/auth/sign-in/context';
const signIn = '/api/admin/auth/sign-in';
const session = '/api/admin/auth/session';

describe('provider sign-in', () => {
  beforeEach(stubAdminBrowserCoordination);
  afterEach(restoreAdminBrowserCoordination);
  it('redirects the protected dashboard and renders only capabilities from the authenticated API', async () => {
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClientTesting(), provideLocationMocks()],
    });
    const http = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    await vi.waitFor(() => http.expectOne(session).flush(null, { status: 401, statusText: 'Unauthorized' }));
    // Without a live refresh credential the renewal is refused and the dashboard redirects.
    await vi.waitFor(() => http.expectOne(context).flush({ requestToken: 'renewal-csrf' }));
    await vi.waitFor(() => http.expectOne('/api/admin/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' }));
    await navigation;
    expect(TestBed.inject(Location).path()).toBe('/auth/sign-in');
    http.expectOne(context).flush({ requestToken: 'fixture-csrf' });
    harness.detectChanges();

    const page: HTMLElement = requiredValue(harness.routeNativeElement);
    const password = requiredValue(page.querySelector<HTMLInputElement>('#sign-in-password'));
    const otp = requiredValue(page.querySelector<HTMLInputElement>('#sign-in-otp'));
    requiredValue(page.querySelector<HTMLInputElement>('#sign-in-email')).value = 'owner@example.test';
    password.value = 'Fixture-password-123';
    otp.value = '012345';
    requiredValue(page.querySelector('form')).dispatchEvent(new Event('submit'));
    const request = http.expectOne(signIn);
    expect(request.request.headers.get('X-Admin-CSRF')).toBe('fixture-csrf');
    expect(password.value).toBe('');
    expect(otp.value).toBe('');
    request.flush({});
    await vi.waitFor(() => http.expectOne(session).flush({
      capabilities: ['admin.invitations.manage'],
      accessExpiresAt: new Date(Date.now() + 60_000).toISOString(),
    }));
    // The overview is localized: the real loader fetches the active dictionary once.
    await vi.waitFor(() => http.expectOne('/assets/i18n/en-IN.json').flush(en));
    await harness.fixture.whenStable();
    harness.detectChanges();

    const dashboard: HTMLElement = requiredValue(harness.routeNativeElement);
    expect(dashboard.querySelector('a[href="/admin-users/invite"]')?.textContent)
      .toContain(en.console.workspaces.administration);
    expect(dashboard.textContent).not.toMatch(/billing|security/i);
    http.verify();
  });
});
