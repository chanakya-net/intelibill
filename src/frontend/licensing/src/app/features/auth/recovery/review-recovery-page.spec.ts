import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { importProvidersFrom } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { restoreAdminBrowserCoordination, stubAdminBrowserCoordination } from '../../../core/auth/admin-browser-coordination.testing';
import { adminTestI18n } from '../../../core/i18n/admin-i18n.testing';
import { AdminSessionService } from '../admin-session.service';
import { ReviewRecoveryPageComponent } from './review-recovery-page.component';

const sessionUrl = '/api/admin/auth/session';
const contextUrl = '/api/admin/auth/sign-in/context';

async function setup(capabilities: readonly string[]) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      importProvidersFrom(adminTestI18n()),
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const session = TestBed.inject(AdminSessionService);
  const check = firstValueFrom(session.check());
  http.expectOne(sessionUrl).flush({
    adminId: 'admin-1',
    sessionId: 'session-1',
    capabilities,
    accessExpiresAt: new Date(Date.now() + 60_000).toISOString(),
  });
  expect(await check).toBe('active');
  const fixture = TestBed.createComponent(ReviewRecoveryPageComponent);
  fixture.detectChanges();
  return { http, session, fixture, element: fixture.nativeElement as HTMLElement };
}

describe('ReviewRecoveryPageComponent capability gate', () => {
  beforeEach(stubAdminBrowserCoordination);
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    restoreAdminBrowserCoordination();
  });

  it('renders the access-denied alert instead of the form when admin.recovery.review is missing', async () => {
    const { http, element } = await setup(['support']);
    http.expectNone(contextUrl);
    expect(element.querySelector('form')).toBeNull();
    expect(element.querySelector('[data-testid="recovery-access-denied"]')?.textContent).toContain(
      'You cannot review administrator recovery.',
    );
    const tabs = [...element.querySelectorAll('.adm-tab')].map((el) => el.getAttribute('href'));
    expect(tabs).toEqual(['/security/sessions']);
  });

  it('renders the recovery form and capability-filtered governance tabs when admin.recovery.review is granted', async () => {
    const { http, element } = await setup(['admin.recovery.review', 'admin.audit.identity.read']);
    http.expectOne(contextUrl).flush({ requestToken: 'owner-csrf' });
    expect(element.querySelector('form')).toBeTruthy();
    expect(element.querySelector('[data-testid="recovery-access-denied"]')).toBeNull();
    const tabs = [...element.querySelectorAll('.adm-tab')].map((el) => el.getAttribute('href'));
    expect(tabs).toEqual(['/security/recovery', '/audit', '/security/sessions']);
  });
});
