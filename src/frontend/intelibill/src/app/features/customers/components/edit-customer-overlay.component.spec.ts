import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it, vi } from 'vitest';

import { EditCustomerOverlayComponent } from './edit-customer-overlay.component';
import type { Customer } from '../services/customer.service';
import { AuthService } from '../../../core/auth/auth.service';
import { CustomersFacade } from '../state/customers.facade';

const overlayRole = 'Owner';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('EditCustomerOverlayComponent', () => {
  function setup(customer: Customer) {
    const facade = {
      submitting: signal(false),
      errorMessage: signal(''),
      clearError: vi.fn(),
      clearMutationStatus: vi.fn(),
      editCustomer: vi.fn(),
    } as unknown as CustomersFacade;

    TestBed.configureTestingModule({
      imports: [
        EditCustomerOverlayComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: CustomersFacade, useValue: facade },
        {
          provide: AuthService,
          useValue: { session: () => ({ activeShopId: 'shop-1', shops: [{ shopId: 'shop-1', role: overlayRole }] }) }
        },
      ],
    });

    const fixture = TestBed.createComponent(EditCustomerOverlayComponent);
    fixture.componentRef.setInput('customer', customer);
    fixture.detectChanges();

    return { fixture, component: fixture.componentInstance, facade };
  }

  it('patches creditLimit from customer input', () => {
    const customer: Customer = {
      customerId: 'c1',
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 1500,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    };

    const { component } = setup(customer);
    expect(component.form.controls.creditLimit.value).toBe(1500);
  });

  it('submits payload with updated creditLimit', () => {
    const customer: Customer = {
      customerId: 'c1',
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 1500,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    };

    const { component, facade } = setup(customer);
    component.form.patchValue({ creditLimit: 2500 });

    component.onSubmit();

    expect(facade.editCustomer).toHaveBeenCalledWith('c1', {
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 2500,
      creditPolicyMode: 'NoCredit',
      creditTermsDays: null,
      gstin: null,
      stateCode: null,
    });
  });

  it('offers only the selectable policies and patches the stored one', () => {
    const base: Customer = {
      customerId: 'c9',
      name: 'Policy',
      phoneNumber: '+919812345670',
      address: null,
      isActive: true,
      creditLimit: 100,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    };
    const enforced = setup({ ...base, creditPolicyMode: 'Enforced', creditTermsDays: 30 });
    expect(enforced.component.creditPolicyOptions().map((option) => option.value)).toEqual(['NoCredit', 'Enforced']);
    expect(enforced.component.form.controls.creditPolicyMode.value).toBe('Enforced');
    expect(enforced.component.form.controls.creditTermsDays.value).toBe(30);
  });

  it('patches and resubmits the customer GSTIN and state', () => {
    const customer: Customer = {
      customerId: 'c2',
      name: 'Bharat Stores',
      phoneNumber: '+919811111111',
      address: '5 Market Lane',
      isActive: true,
      creditLimit: 0,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
      gstin: '29AAGCB7383J1Z4',
      stateCode: '29',
    };

    const { component, facade } = setup(customer);
    expect(component.form.controls.gstin.value).toBe('29AAGCB7383J1Z4');
    expect(component.form.controls.stateCode.value).toBe('29');

    component.form.patchValue({ stateCode: '27' });
    component.onSubmit();
    expect(facade.editCustomer).not.toHaveBeenCalled();
    expect(component.form.hasError('gstinStateMismatch')).toBe(true);

    // An emptied GSTIN is sent as '' so the server clears it rather than keeping the recorded one.
    component.form.patchValue({ gstin: '', stateCode: '27' });
    component.onSubmit();
    expect(facade.editCustomer).toHaveBeenCalledWith('c2', expect.objectContaining({ gstin: null, stateCode: '27' }));
  });

  it('rejects overly large creditLimit', () => {
    const customer: Customer = {
      customerId: 'c1',
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 1500,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    };

    const { component, facade } = setup(customer);
    component.form.patchValue({ creditLimit: 100000000 });

    component.onSubmit();

    expect(component.form.invalid).toBe(true);
    expect(facade.editCustomer).not.toHaveBeenCalled();
  });

  it('rejects whitespace-only required customer fields', () => {
    const customer: Customer = {
      customerId: 'c1',
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 0,
      creditPolicyMode: 'NoCredit',
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    };
    const { component } = setup(customer);
    component.form.patchValue({ name: '   ', phoneNumber: '   ' });

    expect(component.form.controls.name.hasError('required')).toBe(true);
    expect(component.form.controls.phoneNumber.hasError('required')).toBe(true);
  });
});
