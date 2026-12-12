import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, expect, it, vi } from 'vitest';
import { requiredValue } from '../../../../tests/helpers/required-value';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { ADMIN_LIVE_TRANSPORT } from '../../core/live/admin-live-transport';
import { AdminSessionService } from '../auth/admin-session.service';
import { AccountMasterListComponent } from './account-master-list.component';

function setup() {
  const sessionId = signal<string | null>('session');
  TestBed.configureTestingModule({
    imports: [adminTestI18n()],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: ADMIN_LIVE_TRANSPORT, useValue: () => () => {} },
      { provide: AdminSessionService, useValue: { adminId: signal('admin'), sessionId, capabilities: signal(['billing']) } },
    ],
  });
  const fixture = TestBed.createComponent(AccountMasterListComponent);
  fixture.componentRef.setInput('purpose', 'documents');
  fixture.componentRef.setInput('accountId', '');
  fixture.componentRef.setInput('readLabel', 'Read');
  fixture.detectChanges();
  const host: HTMLElement = fixture.nativeElement;
  const input = requiredValue(host.querySelector<HTMLInputElement>('input[type="search"]'));
  const type = (value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  return { fixture, sessionId, type, http: TestBed.inject(HttpTestingController) };
}

afterEach(() => {
  vi.useRealTimers();
  TestBed.resetTestingModule();
});

it('waits for the last account filter and drops pending searches when the session ends', () => {
  vi.useFakeTimers();
  const { fixture, sessionId, type, http } = setup();
  const pending = http.expectOne('/api/admin/auth/sign-in/context');
  type('Ma');
  expect(pending.cancelled).toBe(true);
  vi.advanceTimersByTime(120);
  type('Mart');
  vi.advanceTimersByTime(199);
  http.expectNone(() => true);
  vi.advanceTimersByTime(1);
  http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf' });
  const request = http.expectOne('/api/admin/lookups/billing-accounts');
  expect(request.request.body).toEqual({ query: 'Mart', purpose: 'documents', after: null });
  request.flush({ items: [], nextCursor: null });

  type('Next');
  sessionId.set(null);
  fixture.detectChanges();
  vi.advanceTimersByTime(300);
  http.verify();
});

it('keeps the account list idle when a filter is typed without a session', () => {
  vi.useFakeTimers();
  const { fixture, sessionId, type, http } = setup();
  const pending = http.expectOne('/api/admin/auth/sign-in/context');
  sessionId.set(null);
  fixture.detectChanges();
  expect(pending.cancelled).toBe(true);
  type('Mart');
  vi.advanceTimersByTime(250);
  fixture.detectChanges();
  const host: HTMLElement = fixture.nativeElement;
  expect(host.querySelector('[data-testid="account-master-list"] [role="status"]')).toBeNull();
  http.verify();
});
