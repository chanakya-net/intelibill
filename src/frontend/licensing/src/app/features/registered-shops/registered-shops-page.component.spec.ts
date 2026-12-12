import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { ADMIN_LIVE_TRANSPORT } from '../../core/live/admin-live-transport';
import { AdminSessionService } from '../auth/admin-session.service';
import { RegisteredShopsPageComponent } from './registered-shops-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

function setup(capabilities = ['shop-registrations.read']) {
  const grants = signal(capabilities);
  const live = vi.fn(() => () => {});
  TestBed.configureTestingModule({
    imports: [adminTestI18n(), RegisteredShopsPageComponent],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      { provide: ADMIN_LIVE_TRANSPORT, useValue: live },
      {
        provide: AdminSessionService,
        useValue: {
          state: signal('authenticated'),
          sessionId: signal('sess-1'),
          capabilities: grants,
          settle: vi.fn(),
        },
      },
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(RegisteredShopsPageComponent);
  fixture.detectChanges();
  return { fixture, http, el: fixture.nativeElement as HTMLElement, live, grants };
}

afterEach(() => TestBed.resetTestingModule());

describe('RegisteredShopsPageComponent', () => {
  it('loads and renders the searchable shop directory and updates selection summary', () => {
    const { fixture, http, el } = setup();
    http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf-1' });
    const req = http.expectOne('/api/admin/lookups/registered-shops');
    expect(req.request.body).toEqual({ query: '', after: null });
    req.flush({
      items: [
        { shopId: '11111111-1111-4111-8111-111111111111', name: 'Indiranagar Mart', city: 'Bengaluru', shopReference: 'SHP-001' },
      ],
      nextCursor: null,
    });
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="registered-shops-table"]')?.textContent).toContain('Indiranagar Mart');
    requiredValue(el.querySelector<HTMLTableRowElement>('tbody tr')).click();
    fixture.detectChanges();
    const summary = el.querySelector('[data-testid="registered-shop-summary"]');
    expect(summary?.textContent).toContain('Indiranagar Mart');
    expect(summary?.textContent).toContain('SHP-001');
    http.verify();
  });

  it('cancels the prior lookup immediately and requests only the settled shop filter', () => {
    vi.useFakeTimers();
    try {
      const { fixture, http, el } = setup();
      const pending = http.expectOne('/api/admin/auth/sign-in/context');
      const input = requiredValue(el.querySelector<HTMLInputElement>('input[type="search"]'));
      for (const value of ['Ma', 'Mart']) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
        fixture.detectChanges();
        vi.advanceTimersByTime(120);
      }
      expect(pending.cancelled).toBe(true);
      http.expectNone(() => true);
      vi.advanceTimersByTime(80);
      http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf' });
      const request = http.expectOne('/api/admin/lookups/registered-shops');
      expect(request.request.body).toEqual({ query: 'Mart', after: null });
      request.flush({ items: [], nextCursor: null });
      http.verify();
    } finally {
      vi.useRealTimers();
    }
  });

  it('drops the pending filter when shop access is lost and refreshes on return', () => {
    vi.useFakeTimers();
    try {
      const { fixture, http, el, grants } = setup();
      const pending = http.expectOne('/api/admin/auth/sign-in/context');
      const input = requiredValue(el.querySelector<HTMLInputElement>('input[type="search"]'));
      input.value = 'Mart';
      input.dispatchEvent(new Event('input'));
      expect(pending.cancelled).toBe(true);
      grants.set([]);
      vi.advanceTimersByTime(200);
      fixture.detectChanges();
      http.expectNone(() => true);
      expect(el.querySelector('[role="alert"]')).toBeTruthy();
      grants.set(['shop-registrations.read']);
      fixture.detectChanges();
      http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf' });
      const request = http.expectOne('/api/admin/lookups/registered-shops');
      expect(request.request.body.query).toBe('Mart');
      request.flush({ items: [], nextCursor: null });
      http.verify();
    } finally {
      vi.useRealTimers();
    }
  });

  it('denies operators without shop-registrations.read without issuing lookup calls', () => {
    const { http, el } = setup(['support']);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Registration read permission is required.');
    http.verify();
  });
});
