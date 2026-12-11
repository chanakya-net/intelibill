import { LocalizationService } from '../../../../core/i18n/localization.service';
import { signal } from '@angular/core';
import { PaymentSettlementPreviewService } from '../../../../core/services/payment-settlement-preview.service';
import { disabledTillProviders } from '../../../../../tests/tills/disabled-till.providers';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it, vi } from 'vitest';

import type { MakePaymentRequest } from '../../services/supplier-ledger.service';
import { SupplierPaymentFormComponent } from './supplier-payment-form.component';

type SettlementPreview = ReturnType<ReturnType<PaymentSettlementPreviewService['watch']>>;

const READY_WITH_BILL: SettlementPreview = {
  status: 'ready',
  limit: null,
  targets: [{ id: 'bill-1', label: 'INV-1', open: 100, type: 'SupplierBill' }],
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SupplierPaymentFormComponent', () => {
  const preview = signal<SettlementPreview>({ status: 'ready', limit: null });
  const providers = [
    ...disabledTillProviders(),
    { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
    { provide: PaymentSettlementPreviewService, useValue: { watch: () => preview } },
  ];
  afterEach(() => {
    preview.set({ status: 'ready', limit: null });
    TestBed.resetTestingModule();
  });

  function createSut(): ComponentFixture<SupplierPaymentFormComponent> {
    TestBed.configureTestingModule({
      providers,
      imports: [
        SupplierPaymentFormComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
    });
    return TestBed.createComponent(SupplierPaymentFormComponent);
  }

  function allocationInput(fixture: ComponentFixture<SupplierPaymentFormComponent>): HTMLInputElement | null {
    return (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('fieldset input');
  }

  function typeAllocation(fixture: ComponentFixture<SupplierPaymentFormComponent>, value: string): void {
    const input = allocationInput(fixture);
    if (!input) {
      throw new Error('allocation input not rendered');
    }
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  /** The real preview drops to loading for every new balances request, which destroys the allocation inputs. */
  function reloadPreview(fixture: ComponentFixture<SupplierPaymentFormComponent>): void {
    preview.set({ status: 'loading' });
    fixture.detectChanges();
    expect(allocationInput(fixture)).toBeNull();
    preview.set(READY_WITH_BILL);
    fixture.detectChanges();
  }

  function createWithTypedAllocation(): {
    fixture: ComponentFixture<SupplierPaymentFormComponent>;
    submitted: MakePaymentRequest[];
  } {
    const fixture = createSut();
    const submitted: MakePaymentRequest[] = [];
    fixture.componentInstance.paymentSubmitted.subscribe((payload) => submitted.push(payload));
    fixture.componentRef.setInput('targetId', 'supplier-1');
    preview.set(READY_WITH_BILL);
    fixture.detectChanges();
    fixture.componentInstance.form.controls.amount.setValue(50);
    typeAllocation(fixture, '30');
    return { fixture, submitted };
  }

  it('does not emit when amount is null', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;
    fixture.detectChanges();

    let emitted = false;
    component.paymentSubmitted.subscribe(() => {
      emitted = true;
    });

    component.form.controls.amount.setValue(null);
    component.onSubmit();

    expect(component.form.invalid).toBe(true);
    expect(emitted).toBe(false);
  });

  it('trims notes and emits payload', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;
    fixture.detectChanges();

    const emitted: unknown[] = [];
    component.paymentSubmitted.subscribe((payload) => emitted.push(payload));

    component.form.controls.amount.setValue(500);
    component.form.controls.paymentDate.setValue(new Date(2026, 3, 7));
    component.form.controls.notes.setValue('  bank transfer  ');

    component.onSubmit();

    expect(emitted[0]).toEqual({
      tillOwner: { userId: 'user-1', shopId: 'shop-1' },
      amount: 500,
      paymentDate: '2026-04-07',
      notes: 'bank transfer',
    });
  });

  it('refuses amounts above the current supplier settlement limit', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;
    const submit = vi.fn();
    component.paymentSubmitted.subscribe(submit);
    preview.set({ status: 'ready', limit: 25.50 });
    fixture.detectChanges();

    component.form.controls.amount.setValue(25.51);
    component.onSubmit();
    expect(submit).not.toHaveBeenCalled();

    component.form.controls.amount.setValue(25.50);
    component.onSubmit();
    expect(submit).toHaveBeenCalledWith(expect.objectContaining({ amount: 25.50 }));
  });

  it('sends null notes when notes is blank', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;
    fixture.detectChanges();

    const emitted: unknown[] = [];
    component.paymentSubmitted.subscribe((payload) => emitted.push(payload));

    component.form.controls.amount.setValue(100);
    component.form.controls.paymentDate.setValue(new Date(2026, 3, 7));
    component.form.controls.notes.setValue('   ');

    component.onSubmit();

    expect(emitted[0]).toEqual({
      tillOwner: { userId: 'user-1', shopId: 'shop-1' },
      amount: 100,
      paymentDate: '2026-04-07',
      notes: null,
    });
  });

  it('sends the typed allocation', () => {
    const { fixture, submitted } = createWithTypedAllocation();

    fixture.componentInstance.onSubmit();

    expect(submitted[0]?.allocations).toEqual([{ targetId: 'bill-1', targetType: 'SupplierBill', amount: 30 }]);
  });

  it('clears typed allocations when the payment date changes', () => {
    const { fixture, submitted } = createWithTypedAllocation();

    fixture.componentInstance.form.controls.paymentDate.setValue(new Date(2026, 3, 7));
    reloadPreview(fixture);
    fixture.componentInstance.onSubmit();

    expect(allocationInput(fixture)?.value).toBe('');
    expect(submitted).toHaveLength(1);
    expect(submitted[0]?.allocations).toBeUndefined();
  });

  it('clears typed allocations when the balances are refreshed', () => {
    const { fixture, submitted } = createWithTypedAllocation();

    fixture.componentInstance.refreshSettlementPreview();
    reloadPreview(fixture);
    fixture.componentInstance.onSubmit();

    expect(allocationInput(fixture)?.value).toBe('');
    expect(submitted[0]?.allocations).toBeUndefined();
  });

  it('shows and resends typed allocations after a submit that failed', () => {
    const { fixture, submitted } = createWithTypedAllocation();

    fixture.componentRef.setInput('submitting', true);
    reloadPreview(fixture);
    fixture.componentRef.setInput('submitting', false);
    fixture.componentRef.setInput('serverError', 'errors.unexpected');
    reloadPreview(fixture);
    fixture.componentInstance.onSubmit();

    expect(allocationInput(fixture)?.value).toBe('30');
    expect(submitted[0]?.allocations).toEqual([{ targetId: 'bill-1', targetType: 'SupplierBill', amount: 30 }]);
  });

  it('clears typed allocations after a submit that succeeded', () => {
    const { fixture, submitted } = createWithTypedAllocation();

    fixture.componentRef.setInput('submitting', true);
    reloadPreview(fixture);
    fixture.componentRef.setInput('submitting', false);
    reloadPreview(fixture);
    fixture.componentInstance.onSubmit();

    expect(allocationInput(fixture)?.value).toBe('');
    expect(submitted[0]?.allocations).toBeUndefined();
  });
});
