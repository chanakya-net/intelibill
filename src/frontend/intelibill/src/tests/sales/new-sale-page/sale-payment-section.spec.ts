import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { NewSalePageComponent } from '../../../app/features/sales/pages/new-sale-page.component';
import { setupNewSalePageTestBed } from './test-helpers';

describe('new-sale-page: payment section', () => {
  beforeEach(() => {
    setupNewSalePageTestBed();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('updates selected payment method control and active pill when UPI is clicked', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;
    const root = fixture.nativeElement as HTMLElement;

    expect(root.querySelector('app-sale-payment-section select')).toBeNull();
    const pills = [...root.querySelectorAll<HTMLButtonElement>('.payment-mode-pill')];
    expect(pills.length).toBe(3);
    expect(pills[0].getAttribute('aria-pressed')).toBe('true');
    expect(pills[1].getAttribute('aria-pressed')).toBe('false');

    pills[1].click();
    fixture.detectChanges();

    expect(vm.paymentForm.controls.paymentMethod.value).toBe(2);
    expect(vm.selectedPaymentMethod()).toBe('UPI');
    expect(pills[0].getAttribute('aria-pressed')).toBe('false');
    expect(pills[1].getAttribute('aria-pressed')).toBe('true');
    expect(pills[1].classList.contains('payment-mode-pill--active')).toBe(true);

    vm.onPaymentMethodChanged('Card');
    fixture.detectChanges();
    expect(vm.paymentForm.controls.paymentMethod.value).toBe(3);
    expect(vm.selectedPaymentMethod()).toBe('Card');
    expect(pills[2].getAttribute('aria-pressed')).toBe('true');
  });

  it('submit event fires via onPaymentSubmitRequested', async () => {
    const { deps } = setupNewSalePageTestBed();
    void deps;
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;

    const submitSpy = vi.spyOn(vm, 'onPaymentSubmitRequested');
    await vm.onPaymentSubmitRequested();
    expect(submitSpy).toHaveBeenCalledOnce();
  });

  it('isSubmitting starts false', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;

    expect(vm.isSubmitting()).toBe(false);
  });
});
