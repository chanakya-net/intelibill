import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { AdminSessionService } from '../auth/admin-session.service';
import { AdminRecordPickerComponent } from './admin-record-picker.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

describe('provider record choices', () => {
  afterEach(() => TestBed.resetTestingModule());

  function render() {
    const grants = signal(['billing']);
    TestBed.configureTestingModule({ imports: [adminTestI18n()], providers: [
      provideHttpClient(), provideHttpClientTesting(),
      { provide: AdminSessionService, useValue: { capabilities: grants, adminId: signal('operator'), sessionId: signal('session') } },
    ] });
    const fixture = TestBed.createComponent(AdminRecordPickerComponent);
    fixture.componentRef.setInput('purpose', 'manual-payment');
    fixture.componentRef.setInput('kind', 'orders');
    fixture.componentRef.setInput('parent', 'account-one');
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    const page: HTMLElement = fixture.nativeElement;
    const request = (parent: string) => {
      http.expectOne('/api/admin/auth/sign-in/context').flush({ requestToken: 'csrf' });
      const read = http.expectOne('/api/admin/accounts/' + parent + '/lookups/orders');
      expect(read.request.method).toBe('POST');
      expect(read.request.headers.get('X-Admin-Session')).toBe('session');
      expect(read.request.headers.get('X-Admin-CSRF')).toBe('csrf');
      return read;
    };
    return { fixture, page, http, request, grants };
  }

  it('loads only the chosen parent, discards stale replies and keeps action IDs separate from labels', async () => {
    const { fixture, page, http, request } = render();
    const pick = vi.fn();
    fixture.componentInstance.picked.subscribe(pick);
    requiredValue(page.querySelector('button')).click();
    const old = request('account-one');
    expect(old.request.body).toEqual({ query: '', after: null, purpose: 'manual-payment' });
    fixture.componentRef.setInput('parent', 'account-two');
    fixture.detectChanges();
    expect(old.cancelled).toBe(true);
    requiredValue(page.querySelector('button')).click();
    request('account-two').flush({ accountId: 'account-two', items: [
      { id: 'order-two', name: 'Monthly plan', reference: 'ORD-SAMPLE', currency: 'INR', amountPaise: 12345 },
    ], nextCursor: null });
    await Promise.resolve();
    fixture.detectChanges();
    const option = requiredValue(document.querySelector<HTMLButtonElement>('[data-record-id="order-two"]'));
    expect(option.textContent).toContain('Monthly plan · ₹123.45 · ORD-SAMPLE');
    option.click();
    expect(pick).toHaveBeenCalledWith({ id: 'order-two', label: 'Monthly plan · ₹123.45 · ORD-SAMPLE' });
    fixture.destroy();
    http.verify();
  });

  it('resolves a direct link by exact ID and removes the label when the operator loses access', async () => {
    const { fixture, page, request, grants, http } = render();
    fixture.componentRef.setInput('value', 'existing-order');
    fixture.detectChanges();
    const first = request('account-one');
    expect(first.request.body.query).toBe('existing-order');
    first.flush({ accountId: 'account-one', items: [
      { id: 'existing-order', name: 'Existing plan', reference: 'ORD-EXAMPLE' },
    ], nextCursor: null });
    await Promise.resolve();
    fixture.detectChanges();
    expect(page.textContent).toContain('Existing plan');
    grants.set(['support']);
    fixture.detectChanges();
    expect(page.textContent).not.toContain('Existing plan');
    request('account-one').flush({}, { status: 403, statusText: 'Forbidden' });
    await Promise.resolve();
    fixture.detectChanges();
    expect(page.textContent).not.toContain('ORD-EXAMPLE');
    http.verify();
  });
});
