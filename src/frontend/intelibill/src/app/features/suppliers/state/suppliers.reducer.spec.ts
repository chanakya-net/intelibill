import type { SupplierLedgerEntry } from '../services/supplier-ledger.service';
import type { Supplier } from '../services/supplier.service';
import { SuppliersActions } from './suppliers.actions';
import { suppliersReducer } from './suppliers.reducer';

const supplierA: Supplier = {
  supplierId: 's1',
  name: 'Fresh Foods',
  contactPersonName: 'Ramesh',
  contactPersonPhone: '+919999999999',
  address: 'Address 1',
  city: 'City',
  stateCode: '29', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null, stateName: 'Karnataka',
  pin: '560001',
  isSystem: false,
  isActive: true,
  isPreferred: false,
  balanceDue: 1500,
};

const supplierB: Supplier = {
  supplierId: 's2',
  name: 'Alpha Traders',
  contactPersonName: null,
  contactPersonPhone: null,
  address: 'Address 2',
  city: 'City',
  stateCode: '29', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null, stateName: 'Karnataka',
  pin: '560002',
  isSystem: false,
  isActive: true,
  isPreferred: true,
  balanceDue: 100,
};

const ledgerEntries: readonly SupplierLedgerEntry[] = [
  {
    id: 'l1',
    supplierId: 's1',
    entryType: 'GOODS_RECEIVED',
    amount: 400,
    entryDate: '2026-04-01T00:00:00Z',
    notes: null,
  },
];

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('suppliersReducer', () => {
  const initialState = suppliersReducer(undefined, { type: '@@INIT' } as never);

  it('sets and sorts suppliers when load succeeds', () => {
    const next = suppliersReducer(
      initialState,
      SuppliersActions.loadSuppliersSucceeded({ suppliers: [supplierA, supplierB] })
    );

    expect(next.ids).toEqual(['s2', 's1']);
    expect(next.entities['s1']).toEqual(supplierA);
    expect(next.entities['s2']).toEqual(supplierB);
  });

  it('adds supplier on add success', () => {
    const state = suppliersReducer(initialState, SuppliersActions.addSupplierRequested({ payload: {
      name: 'Any',
      contactPersonName: null,
      contactPersonPhone: null,
      address: 'Address',
      city: 'City',
      stateCode: '29', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null,
      pin: '560001',
      isActive: true,
      isPreferred: false,
    } }));

    const next = suppliersReducer(state, SuppliersActions.addSupplierSucceeded({ supplier: supplierA }));

    expect(next.submitting).toBe(false);
    expect(next.lastMutationType).toBe('add-supplier');
    expect(next.lastMutationSucceeded).toBe(true);
    expect(next.entities['s1']).toEqual(supplierA);
  });

  it('updates supplier on edit success', () => {
    const withSupplier = suppliersReducer(
      initialState,
      SuppliersActions.loadSuppliersSucceeded({ suppliers: [supplierA] })
    );

    const next = suppliersReducer(
      withSupplier,
      SuppliersActions.editSupplierSucceeded({
        supplier: {
          ...supplierA,
          isPreferred: true,
        },
      })
    );

    expect(next.entities['s1']?.isPreferred).toBe(true);
    expect(next.lastMutationType).toBe('edit-supplier');
    expect(next.lastMutationSucceeded).toBe(true);
  });

  it('handles ledger load lifecycle', () => {
    const loading = suppliersReducer(
      initialState,
      SuppliersActions.loadSupplierLedgerRequested({ supplierId: 's1' })
    );

    const loaded = suppliersReducer(
      loading,
      SuppliersActions.loadSupplierLedgerSucceeded({ supplierId: 's1', entries: ledgerEntries })
    );

    const cleared = suppliersReducer(loaded, SuppliersActions.clearLedger());

    expect(loading.loadingLedger).toBe(true);
    expect(loading.currentLedgerSupplierId).toBe('s1');
    expect(loaded.loadingLedger).toBe(false);
    expect(loaded.ledgerEntries).toEqual(ledgerEntries);
    expect(cleared.currentLedgerSupplierId).toBeNull();
    expect(cleared.ledgerEntries).toEqual([]);
  });

  it('makePaymentRequested sets submitting state', () => {
    const next = suppliersReducer(
      initialState,
      SuppliersActions.makePaymentRequested({
        supplierId: 's1',
        payload: { amount: 500, paymentDate: '2026-04-07', notes: null },
      })
    );

    expect(next.submitting).toBe(true);
    expect(next.lastMutationType).toBe('make-payment');
    expect(next.lastMutationSucceeded).toBe(false);
    expect(next.errorMessage).toBe('');
  });

  it('makePaymentSucceeded sets success state', () => {
    const submitting = suppliersReducer(
      initialState,
      SuppliersActions.makePaymentRequested({
        supplierId: 's1',
        payload: { amount: 500, paymentDate: '2026-04-07', notes: null },
      })
    );

    const next = suppliersReducer(
      submitting,
      SuppliersActions.makePaymentSucceeded({
        entry: { id: 'e1', supplierId: 's1', entryType: 'PAYMENT_MADE', amount: 500, entryDate: '2026-04-07', notes: null },
      })
    );

    expect(next.submitting).toBe(false);
    expect(next.lastMutationType).toBe('make-payment');
    expect(next.lastMutationSucceeded).toBe(true);
    expect(next.errorMessage).toBe('');
  });

  it('makePaymentFailed sets error state', () => {
    const next = suppliersReducer(
      initialState,
      SuppliersActions.makePaymentFailed({ errorMessage: 'errors.suppliers.unableToMakePayment' })
    );

    expect(next.submitting).toBe(false);
    expect(next.lastMutationType).toBe('make-payment');
    expect(next.lastMutationSucceeded).toBe(false);
    expect(next.errorMessage).toBe('errors.suppliers.unableToMakePayment');
  });
});
