import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of } from 'rxjs';

import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { stubMemoryStorage } from '../billing.test-utils';
import { BillingMembersComponent } from './billing-members.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('BillingMembersComponent', () => {
  const accountId = 'billing-fixture';
  const manager = {
    memberId: 'member-b', role: 'Manager', revision: 2, isCurrent: false,
    reference: 'MEM-7K3M-P9X2', displayName: 'Shared manager name',
  };
  const accountUrl = `${API_BASE_URL}/billing/accounts/${accountId}`;
  let http: HttpTestingController;

  beforeEach(() => {
    stubMemoryStorage();
    TestBed.configureTestingModule({
      imports: [BillingMembersComponent, TranslocoTestingModule.forRoot({ langs: {} })],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ accountId })) } },
        { provide: AuthService, useValue: { session: signal({ user: { id: 'fixture-owner' } }) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    TestBed.resetTestingModule();
  });

  function render(ownerRevision: number | null) {
    const fixture = TestBed.createComponent(BillingMembersComponent);
    fixture.detectChanges();
    http.expectOne(`${accountUrl}/members`).flush({
      accountName: 'Fixture billing account',
      members: [
        { memberId: 'member-a', role: ownerRevision ? 'Owner' : 'Manager', revision: 1, isCurrent: true },
        ...(ownerRevision ? [manager] : []),
      ],
      ownerRevision,
      nextCursor: null,
    });
    fixture.detectChanges();
    return fixture;
  }

  it('shows the roster to Managers with no delegation control', () => {
    const root = render(null).nativeElement as HTMLElement;
    expect(root.querySelector('[data-testid="billing-member-row"]')?.textContent).toContain('billing.roles.Manager');
    expect(root.querySelector('[data-testid="billing-invite-submit"]')).toBeNull();
  });

  it('uses a private exact address to identify an existing manager before opening the removal review', () => {
    const fixture = render(3);
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelectorAll('[data-testid="billing-member-row"]')[1].textContent).toContain('Shared manager name');
    expect(root.querySelectorAll('[data-testid="billing-member-row"]')[1].textContent).toContain('MEM-7K3M-P9X2');
    const form = requiredValue(root.querySelector<HTMLFormElement>('[data-testid="billing-find-member"]'));
    requiredValue(form.querySelector('input')).value = 'verified-fixture@example.test';
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    const request = http.expectOne({ method: 'POST', url: `${accountUrl}/members/lookup` });
    expect(request.request.body).toEqual({ recipientKind: 'email', recipient: 'verified-fixture@example.test' });
    request.flush({ member: manager });
    fixture.detectChanges();
    const result = requiredValue(root.querySelector<HTMLButtonElement>('[data-testid="billing-found-member"]'));
    expect(result.parentElement?.textContent).toContain('MEM-7K3M-P9X2');
    result.click();
    fixture.detectChanges();
    expect(document.querySelector('[data-testid="billing-remove-form"]')?.textContent).toContain('Shared manager name');
    http.expectNone(`${accountUrl}/members/member-b/remove`);
  });

  it('repeats the same issue request after an unknown outcome', () => {
    const fixture = render(3);
    const root = fixture.nativeElement as HTMLElement;
    const input = requiredValue(root.querySelector<HTMLInputElement>('[data-testid="billing-invite-recipient"]'));
    input.value = 'verified-fixture@example.test';
    const form = requiredValue(input.form);
    form.dispatchEvent(new Event('submit'));
    const first = http.expectOne({ method: 'POST', url: `${accountUrl}/invitations` });
    expect(first.request.body).toMatchObject({ expectedOwnerRevision: 3, recipientKind: 'email', recipient: input.value });
    first.error(new ProgressEvent('error'));
    fixture.detectChanges();
    expect(input.readOnly).toBe(true);

    form.dispatchEvent(new Event('submit'));
    const retry = http.expectOne({ method: 'POST', url: `${accountUrl}/invitations` });
    expect(retry.request.body).toEqual(first.request.body);
    retry.flush({ operationKey: retry.request.body.operationKey }, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();
    expect(input.value).toBe('');
    expect(root.querySelector('[data-testid="billing-invite-notice"]')).not.toBeNull();
  });

  it('confirms and retries only the frozen manager removal', () => {
    const fixture = render(3);
    const root = fixture.nativeElement as HTMLElement;
    const path = `${accountUrl}/members/member-b/remove`;
    const removal = root.querySelector<HTMLButtonElement>('[data-testid="billing-remove-manager"]');
    expect(removal).not.toBeNull();
    requiredValue(removal).click();
    fixture.detectChanges();
    requiredValue(document.querySelector<HTMLButtonElement>('[data-testid="billing-remove-cancel"]')).click();
    fixture.detectChanges();
    http.expectNone(path);

    requiredValue(removal).click();
    fixture.detectChanges();
    const form = requiredValue(document.querySelector<HTMLFormElement>('[data-testid="billing-remove-form"]'));
    const reason = requiredValue(form.querySelector('textarea'));
    reason.value = 'Delegation ended';
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    const first = http.expectOne({ method: 'POST', url: path });
    expect(first.request.body).toMatchObject({ expectedVersion: 2, reason: 'Delegation ended' });
    first.error(new ProgressEvent('error'));
    fixture.destroy();

    const reopened = render(3);
    reopened.nativeElement.querySelector('[data-testid="billing-remove-retry"]').click();
    const retry = http.expectOne({ method: 'POST', url: path });
    expect(retry.request.body).toEqual(first.request.body);
    retry.flush({ memberId: 'member-b' });
    http.expectOne(`${accountUrl}/members`).flush({
      accountName: 'Fixture billing account', members: [], ownerRevision: 3, nextCursor: null,
    });
    reopened.detectChanges();
    expect(reopened.nativeElement.querySelector('[data-testid="billing-remove-retry"]')).toBeNull();
  });

  it('clears the roster on an account denial', () => {
    const fixture = render(null);
    const root = fixture.nativeElement as HTMLElement;
    window.dispatchEvent(new Event('focus'));
    http.expectOne(`${accountUrl}/members`).flush({ code: 'Billing.AccountAccessDenied' },
      { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(root.querySelector('[data-testid="billing-member-row"]')).toBeNull();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('billing.denied');
  });
});
