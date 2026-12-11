import type { Signal } from '@angular/core';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Store } from '@ngrx/store';
import { vi } from 'vitest';

import type { Customer } from '../services/customer.service';
import { CustomersActions } from './customers.actions';
import { CustomersFacade } from './customers.facade';
import {
  selectAllCustomers,
  selectErrorMessage,
  selectLastMutationSucceeded,
  selectLastMutationType,
  selectLoadingCustomers,
  selectSubmitting,
} from './customers.selectors';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CustomersFacade', () => {
  const dispatch = vi.fn();
  const customersSignal = signal<Customer[]>([
    {
      customerId: 'c1',
      name: 'Alice',
      phoneNumber: '+9198',
      address: null,
      isActive: true,
      creditLimit: 0,
      creditPolicyMode: 'NoCredit' as const,
      purchaseCount: 0,
      lifetimeRevenue: 0,
      currentMonthRevenue: 0,
    },
  ]);
  const boolSignal = signal(false);
  const errorSignal = signal('');
  const mutationTypeSignal = signal<'add-customer' | 'edit-customer' | null>(null);

  const store = {
    dispatch,
    selectSignal: vi.fn((selector: unknown): Signal<unknown> => {
      if (selector === selectAllCustomers) return customersSignal;
      if (selector === selectLoadingCustomers) return boolSignal;
      if (selector === selectSubmitting) return boolSignal;
      if (selector === selectErrorMessage) return errorSignal;
      if (selector === selectLastMutationType) return mutationTypeSignal;
      if (selector === selectLastMutationSucceeded) return boolSignal;
      return signal(null);
    }),
  };

  let facade: CustomersFacade;

  beforeEach(() => {
    dispatch.mockReset();
    TestBed.configureTestingModule({
      providers: [CustomersFacade, { provide: Store, useValue: store }],
    });
    facade = TestBed.inject(CustomersFacade);
  });

  it('exposes allCustomers from store', () => {
    expect(facade.allCustomers()).toEqual(customersSignal());
  });

  it('loadCustomers dispatches loadCustomersRequested', () => {
    facade.loadCustomers();
    expect(dispatch).toHaveBeenCalledWith(
      expect.objectContaining({
        type: CustomersActions.directoryRequested.type,
        requestId: expect.any(String),
      }),
    );
  });

  it('addCustomer dispatches addCustomerRequested', () => {
    const payload = {
      name: 'Bob',
      phoneNumber: '+9199',
      address: null,
      isActive: true,
      creditLimit: 0,
      creditPolicyMode: 'NoCredit' as const,
      gstin: null,
      stateCode: null,
    };
    facade.addCustomer(payload);
    expect(dispatch).toHaveBeenCalledWith(CustomersActions.addCustomerRequested({ payload }));
  });

  it('editCustomer dispatches editCustomerRequested', () => {
    const payload = {
      name: 'Bob Updated',
      phoneNumber: '+9199',
      address: null,
      isActive: true,
      creditLimit: 100,
      creditPolicyMode: 'NoCredit' as const,
      gstin: null,
      stateCode: null,
    };
    facade.editCustomer('c1', payload);
    expect(dispatch).toHaveBeenCalledWith(
      CustomersActions.editCustomerRequested({ customerId: 'c1', payload }),
    );
  });

  it('clearError dispatches clearError', () => {
    facade.clearError();
    expect(dispatch).toHaveBeenCalledWith(CustomersActions.clearError());
  });

  it('clearMutationStatus dispatches clearMutationStatus', () => {
    facade.clearMutationStatus();
    expect(dispatch).toHaveBeenCalledWith(CustomersActions.clearMutationStatus());
  });
});
