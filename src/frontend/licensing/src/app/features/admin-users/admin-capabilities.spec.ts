import { HttpErrorResponse } from '@angular/common/http';
import { importProvidersFrom, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { adminTestI18n } from '../../core/i18n/admin-i18n.testing';
import { AdminSessionService, type SessionNotice } from '../auth/admin-session.service';
import { AdminCapabilitiesApi, type AdministratorAccess, manageAdminAccess } from './admin-capabilities-api.service';
import { AdminCapabilitiesPageComponent } from './admin-capabilities-page.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

const operator: AdministratorAccess = {
  id: 'operator',
  email: 'operator@example.test',
  version: 51,
  capabilities: ['support'],
  mfaEnrolled: true,
  disabled: false,
  isCurrent: false,
};

const secondAdmin: AdministratorAccess = {
  id: 'auditor',
  email: 'auditor@example.test',
  version: 12,
  capabilities: ['billing', 'support'],
  mfaEnrolled: false,
  disabled: false,
  isCurrent: false,
};

function render(
  capabilities: string[] = [manageAdminAccess],
  initialRows: readonly AdministratorAccess[] = [operator],
) {
  const grants = signal(capabilities);
  const notice = signal<SessionNotice>('none');
  const check = vi.fn(() => of('active'));
  const list = vi.fn(() => of({ items: initialRows, nextCursor: null }));
  const update = vi.fn(() => of(operator));
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      importProvidersFrom(adminTestI18n()),
      { provide: AdminSessionService, useValue: { capabilities: grants, notice, check } },
      { provide: AdminCapabilitiesApi, useValue: { list, update } },
    ],
  });
  const view = TestBed.createComponent(AdminCapabilitiesPageComponent);
  view.detectChanges();
  const page = view.nativeElement as HTMLElement;
  const select = (id = operator.id) => {
    const rowButton = requiredValue(page.querySelector<HTMLButtonElement>(`[data-testid="admin-row-${id}"]`));
    rowButton.click();
    view.detectChanges();
  };
  const submit = (confirmed: boolean) => {
    requiredValue(page.querySelector<HTMLSelectElement>('#reason')).value = 'access-review';
    requiredValue(page.querySelector<HTMLInputElement>('[name="confirmed"]')).checked = confirmed;
    requiredValue(page.querySelector('form')).dispatchEvent(new Event('submit', { cancelable: true }));
    view.detectChanges();
  };
  return { page, view, select, submit, list, update, check, grants, notice };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('administrator access editor', () => {
  it('submits individually selected grants with the loaded version and confirmation', () => {
    const { page, select, submit, update } = render();
    select();
    const boxes = [...page.querySelectorAll<HTMLInputElement>('[name="grant"]')];
    expect(boxes).toHaveLength(6);
    expect(boxes.filter((box) => box.checked).map((box) => box.value)).toEqual(['support']);
    requiredValue(page.querySelector<HTMLInputElement>('[value="shop-registrations.read"]')).checked = true;
    requiredValue(page.querySelector<HTMLInputElement>('[value="security-administrator"]')).checked = true;

    submit(false);
    expect(update).not.toHaveBeenCalled();
    submit(true);
    expect(update).toHaveBeenCalledWith('operator', {
      capabilities: ['shop-registrations.read', 'support', 'security-administrator'],
      expectedVersion: 51,
      reason: 'access-review',
      confirmed: true,
      disable: false,
    });
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Administrator access saved.');
  });

  it('filters administrators in the split master pane and shows invite link when permitted', () => {
    const { page, view } = render([manageAdminAccess, 'admin.invitations.manage'], [operator, secondAdmin]);
    expect(page.querySelector('[data-testid="invite-admin-link"]')?.getAttribute('href')).toBe('/admin-users/invite');
    expect(page.querySelectorAll('.adm-master-row')).toHaveLength(2);

    const search = requiredValue(page.querySelector<HTMLInputElement>('#admin-filter'));
    search.value = 'auditor';
    search.dispatchEvent(new Event('input'));
    view.detectChanges();
    expect(page.querySelectorAll('.adm-master-row')).toHaveLength(1);
    expect(page.querySelector('[data-testid="admin-row-auditor"]')?.textContent).toContain('auditor@example.test');
    expect(page.querySelector('[data-testid="admin-row-auditor"]')?.textContent).toContain('MFA pending');
  });

  it('requires a new sign-in after stale MFA and clears the form when the session ends', () => {
    const { page, select, submit, update, grants, notice, view } = render();
    update.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 403,
            error: { code: 'Admin.RecentMfaRequired' },
          }),
      ),
    );
    select();
    submit(true);
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('within five minutes');
    expect(page.querySelector('a[href^="/auth/sign-in"]')).toBeTruthy();
    submit(true);
    expect(update).toHaveBeenCalledOnce();

    grants.set([]);
    notice.set('ended');
    view.detectChanges();
    expect(page.querySelector('form')).toBeNull();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('session ended');
  });

  it('discards conflicting choices and waits for an explicit reload', () => {
    const { page, select, submit, list, update, view } = render();
    update.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { code: 'Admin.CapabilityVersionConflict' },
          }),
      ),
    );
    select();
    submit(true);
    expect(page.querySelector('form')).toBeNull();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('Reload before editing');
    expect(list).toHaveBeenCalledOnce();

    requiredValue(page.querySelector<HTMLButtonElement>('[data-testid="reload-administrators"]')).click();
    view.detectChanges();
    expect(list).toHaveBeenCalledTimes(2);
    expect(update).toHaveBeenCalledOnce();
  });

  it('does not load administrator rows for a Billing-only session', () => {
    const { page, list } = render(['billing']);
    expect(list).not.toHaveBeenCalled();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('You cannot manage administrator access.');
  });
});
