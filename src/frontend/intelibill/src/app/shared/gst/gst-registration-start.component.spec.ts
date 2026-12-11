import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { GstRegistrationStartComponent } from './gst-registration-start.component';
import { requiredValue } from '../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstRegistrationStartComponent', () => {
  const lookupGstRegistration = vi.fn();

  function setup() {
    TestBed.configureTestingModule({
      imports: [
        GstRegistrationStartComponent,
        TranslocoTestingModule.forRoot({
          langs: { en: { shops: { createGst: { pending: 'Try again in {{ seconds }} seconds.' } } } },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
          preloadLangs: true,
        }),
      ],
    });

    const fixture = TestBed.createComponent(GstRegistrationStartComponent);
    fixture.componentRef.setInput('lookupRegistration', lookupGstRegistration);
    fixture.componentRef.setInput('initialGstin', '29ABCDE1234F1ZW');
    fixture.detectChanges();
    const host: HTMLElement = fixture.nativeElement;
    return {
      fixture,
      component: fixture.componentInstance,
      find: requiredValue(host.querySelector<HTMLButtonElement>('[data-testid="create-gst-find"]')),
      countdown: () => host.querySelector('[role="timer"]')?.textContent?.trim(),
      announcement: () => host.querySelector('[role="status"]')?.textContent?.trim(),
    };
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    lookupGstRegistration.mockReset().mockReturnValue(of({ retryAfterSeconds: 3 }));
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    vi.useRealTimers();
  });

  it('shows the remaining seconds and enables a manual retry at zero', () => {
    const { fixture, component, find, countdown, announcement } = setup();

    expect(announcement()).toBe('');
    find.click();
    fixture.detectChanges();
    expect(component.retryAfter()).toBe(3);
    expect(announcement()).toBe('Try again in 3 seconds.');
    expect(find.disabled).toBe(true);

    vi.advanceTimersByTime(1_000);
    fixture.detectChanges();
    expect(component.retryAfter()).toBe(2);
    expect(countdown()).toBe('Try again in 2 seconds.');
    expect(announcement()).toBe('Try again in 3 seconds.');
    component.find();
    expect(lookupGstRegistration).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(2_000);
    fixture.detectChanges();
    expect(countdown()).toBeUndefined();
    expect(announcement()).toBe('');
    expect(find.disabled).toBe(false);
    expect(lookupGstRegistration).toHaveBeenCalledTimes(1);

    find.click();
    expect(lookupGstRegistration).toHaveBeenCalledTimes(2);
  });

  it('recalculates remaining time after a delayed tick', () => {
    const { fixture, component, find } = setup();

    find.click();
    vi.setSystemTime(Date.now() + 5_000);
    vi.advanceTimersByTime(1_000);
    fixture.detectChanges();

    expect(component.retryAfter()).toBeNull();
    expect(find.disabled).toBe(false);
    expect(lookupGstRegistration).toHaveBeenCalledTimes(1);
  });

  it('cancels the original countdown when the GSTIN changes', () => {
    const { fixture, component, find, announcement } = setup();

    find.click();
    vi.advanceTimersByTime(1_000);
    component.gstin.setValue('27AAPFU0939F1ZV');
    fixture.detectChanges();
    expect(find.disabled).toBe(false);
    expect(announcement()).toBe('');

    find.click();
    vi.advanceTimersByTime(2_000);
    fixture.detectChanges();

    expect(component.retryAfter()).toBe(1);
    expect(find.disabled).toBe(true);
    expect(lookupGstRegistration).toHaveBeenCalledTimes(2);
  });

  it('blocks lookup when shop access is blocked and maps permission/session failures explicitly', () => {
    const { fixture, component, find } = setup();
    fixture.componentRef.setInput('blocked', true);
    fixture.detectChanges();

    expect(find.disabled).toBe(true);
    component.find();
    expect(lookupGstRegistration).not.toHaveBeenCalled();

    fixture.componentRef.setInput('blocked', false);
    fixture.detectChanges();
    lookupGstRegistration.mockReturnValueOnce(
      throwError(() => ({ status: 403, error: { code: 'Supplier.UserIsNotOwner' } })),
    );
    component.find();
    expect(component.lookupError()).toBe('errors.suppliers.onlyOwnerCanManageSuppliers');

    lookupGstRegistration.mockReturnValueOnce(throwError(() => ({ status: 403, error: {} })));
    component.find();
    expect(component.lookupError()).toBe('shops.createGst.forbidden');

    lookupGstRegistration.mockReturnValueOnce(throwError(() => ({ status: 401, error: {} })));
    component.find();
    expect(component.lookupError()).toBe('errors.auth.sessionVerificationFailed');
  });

  it('blocks choice continuation and manual entry while blocked and keeps cancel enabled when allowed', () => {
    const { fixture, component } = setup();
    const completed = vi.fn();
    component.completed.subscribe(completed);
    fixture.componentRef.setInput('blocked', true);
    fixture.componentRef.setInput('canCancel', true);
    component.previous();
    fixture.detectChanges();

    const host: HTMLElement = fixture.nativeElement;
    const form = host.querySelector<HTMLFormElement>('form');
    const continueBtn = host.querySelector<HTMLButtonElement>('[data-testid="create-gst-continue"]');
    expect(form?.hasAttribute('inert')).toBe(false);
    expect(continueBtn?.disabled).toBe(true);

    component.hasGstin.setValue('unregistered');
    component.continue();
    component.manual();
    expect(completed).not.toHaveBeenCalled();

    fixture.componentRef.setInput('canCancel', false);
    fixture.detectChanges();
    expect(form?.hasAttribute('inert')).toBe(true);
  });
});
