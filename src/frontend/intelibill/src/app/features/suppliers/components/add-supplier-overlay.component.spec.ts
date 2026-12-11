import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AddSupplierOverlayComponent } from './add-supplier-overlay.component';
import { PartyGstLookupService } from '../../../core/services/party-gst-lookup.service';
import { SuppliersFacade } from '../state/suppliers.facade';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AddSupplierOverlayComponent', () => {
  const blockingMessage = signal<string | null>(null);
  const access = { blockingMessage, scope: signal(null), checking: signal(false) };

  const isSubmittingSignal = signal(false);
  const errorSignal = signal('');

  const suppliersFacade = {
    isSubmitting: isSubmittingSignal,
    errorMessage: errorSignal,
    clearError: vi.fn(),
    clearMutationStatus: vi.fn(),
    addSupplier: vi.fn(),
  };

  function setup(): AddSupplierOverlayComponent {
    TestBed.configureTestingModule({
      imports: [
        AddSupplierOverlayComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: SuppliersFacade, useValue: suppliersFacade },
        { provide: PartyGstLookupService, useValue: { lookupRegistration: vi.fn() } },
        { provide: OperatingAccessHintService, useValue: access },
      ],
    });

    const fixture = TestBed.createComponent(AddSupplierOverlayComponent);
    fixture.detectChanges();
    fixture.componentInstance.startDetails({ kind: 'manual' });
    fixture.detectChanges();
    return fixture.componentInstance;
  }

  beforeEach(() => {
    blockingMessage.set(null);
    suppliersFacade.clearError.mockReset();
    suppliersFacade.clearMutationStatus.mockReset();
    suppliersFacade.addSupplier.mockReset();
    isSubmittingSignal.set(false);
    errorSignal.set('');
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('does not submit when contact phone is invalid', () => {
    const component = setup();

    component.form.controls.name.setValue('Supplier');
    component.form.controls.contactPersonPhone.setValue('123');
    component.form.controls.address.setValue('Address');
    component.form.controls.city.setValue('City');
    component.form.controls.gst.controls.stateCode.setValue('29');
    component.form.controls.pin.setValue('560001');

    component.onSubmit();

    expect(component.form.controls.contactPersonPhone.invalid).toBe(true);
    expect(suppliersFacade.addSupplier).not.toHaveBeenCalled();
  });

  it('rejects whitespace-only required supplier fields', () => {
    const component = setup();

    component.form.patchValue({
      name: '   ',
      address: '   ',
      city: '   ',
      gst: { stateCode: '' },
      pin: '   ',
    });

    expect(component.form.invalid).toBe(true);
    expect(component.form.controls.name.hasError('required')).toBe(true);
    expect(component.form.controls.address.hasError('required')).toBe(true);
  });

  it('submits an empty optional contact phone as null', () => {
    const component = setup();

    component.form.patchValue({
      name: 'Fresh Foods',
      address: '42 MG Road',
      city: 'Bengaluru',
      gst: { stateCode: '29' },
      pin: '560001',
    });

    component.onSubmit();

    expect(component.form.controls.contactPersonPhone.valid).toBe(true);
    expect(suppliersFacade.addSupplier).toHaveBeenCalledWith(
      expect.objectContaining({ contactPersonPhone: null }),
    );
  });

  it('dispatches add supplier request with trimmed payload', () => {
    const component = setup();

    component.form.controls.name.setValue('  Fresh Foods  ');
    component.form.controls.contactPersonName.setValue('  Ramesh  ');
    component.form.controls.contactPersonPhone.setValue('+919999999999');
    component.form.controls.address.setValue(' 42 MG Road ');
    component.form.controls.city.setValue(' Bengaluru ');
    component.form.controls.gst.controls.stateCode.setValue('29');
    component.form.controls.pin.setValue(' 560001 ');
    component.form.controls.isActive.setValue(true);
    component.form.controls.isPreferred.setValue(true);

    component.onSubmit();

    expect(suppliersFacade.clearError).toHaveBeenCalled();
    expect(suppliersFacade.clearMutationStatus).toHaveBeenCalled();
    expect(suppliersFacade.addSupplier).toHaveBeenCalledWith({
      name: 'Fresh Foods',
      contactPersonName: 'Ramesh',
      contactPersonPhone: '+919999999999',
      address: '42 MG Road',
      city: 'Bengaluru',
      stateCode: '29',
      registrationType: 'Unregistered',
      gstin: null,
      pan: null,
      legalName: null,
      pin: '560001',
      isActive: true,
      isPreferred: true,
    });
  });

  it('requires a customer contact phone for both records and sends the matching GST lookup ID', () => {
    const component = setup();
    component.startDetails({
      kind: 'lookup',
      registration: {
        lookupId: 'lookup-supplier',
        gstin: '29ABCDE1234F1ZW',
        legalName: 'Fresh Foods LLP',
        tradeName: null,
        status: 'Active',
        taxpayerType: 'SEZ Unit',
        address: {
          full: '42 MG Road', city: 'Bengaluru', district: null,
          state: 'Karnataka', stateCode: '29', pincode: '560001',
        },
        eInvoiceEnabled: null,
      },
    });
    expect(component.form.getRawValue()).toMatchObject({
      name: 'Fresh Foods LLP',
      address: '42 MG Road',
      city: 'Bengaluru',
      pin: '560001',
      gst: { gstin: '29ABCDE1234F1ZW', stateCode: '29', registrationType: 'Sez', pan: 'ABCDE1234F' },
    });
    component.form.controls.alsoAddAsCustomer.setValue(true);

    component.onSubmit();

    expect(component.form.hasError('customerPhoneRequired')).toBe(true);
    expect(suppliersFacade.addSupplier).not.toHaveBeenCalled();

    component.form.controls.contactPersonPhone.setValue('+919999999999');
    component.onSubmit();
    expect(suppliersFacade.addSupplier).toHaveBeenCalledWith(
      expect.objectContaining({ alsoAddAsCustomer: true, contactPersonPhone: '+919999999999', gstLookupId: 'lookup-supplier' }),
    );

    component.keepManualDetails();
    component.onSubmit();
    expect(suppliersFacade.addSupplier.mock.calls[1][0]).not.toHaveProperty('gstLookupId');

    component.startDetails({ kind: 'unregistered' });
    expect(component.form.getRawValue()).toMatchObject({
      name: 'Fresh Foods LLP',
      gst: { gstin: '', stateCode: '29', registrationType: 'Unregistered', pan: '', legalName: '' },
    });
  });

  it('does not request a customer counterpart for an overseas supplier', () => {
    const component = setup();
    component.form.patchValue({
      name: 'Fresh Foods', address: '42 Market Road', city: 'Toronto', pin: 'AB1 2C3',
      gst: { registrationType: 'Overseas' }, alsoAddAsCustomer: true,
    });

    component.onSubmit();

    expect(component.canAddCustomer()).toBe(false);
    expect(suppliersFacade.addSupplier).toHaveBeenCalledOnce();
    expect(suppliersFacade.addSupplier.mock.calls[0][0]).not.toHaveProperty('alsoAddAsCustomer');
  });

  it('retains valid draft values when access changes before submit', () => {
    const component = setup();
    component.form.patchValue({
      name: 'Fresh Foods', address: '42 MG Road', city: 'Bengaluru', gst: { stateCode: '29' }, pin: '560001',
    });
    blockingMessage.set('billing.status.tradingAuthority.expired');

    component.onSubmit();

    expect(component.form.valid).toBe(true);
    expect(component.form.controls.name.value).toBe('Fresh Foods');
    expect(suppliersFacade.addSupplier).not.toHaveBeenCalled();
  });

  it('re-applies GSTIN on same-registration re-lookup and blocks resubmit on expired lookup', () => {
    const component = setup();
    const base = {
      lookupId: 'lookup-1',
      gstin: '29ABCDE1234F1ZW',
      legalName: 'Fresh Foods LLP',
      tradeName: 'Fresh Foods',
      status: 'Active',
      taxpayerType: 'Composition Scheme',
      address: {
        full: '42 MG Road', city: 'Bengaluru', district: null,
        state: 'Karnataka', stateCode: '29', pincode: '560001',
      },
      eInvoiceEnabled: null,
    };
    component.startDetails({ kind: 'lookup', registration: base });
    component.form.controls.gst.controls.gstin.setValue('29ABCDE1234F2ZV');
    component.startDetails({ kind: 'lookup', registration: { ...base, lookupId: 'lookup-2' } });
    component.onSubmit();

    expect(component.form.controls.gst.controls.gstin.value).toBe('29ABCDE1234F1ZW');
    expect(suppliersFacade.addSupplier).toHaveBeenCalledWith(expect.objectContaining({ gstLookupId: 'lookup-2' }));

    suppliersFacade.addSupplier.mockReset();
    errorSignal.set('shops.createGst.expired');
    component.onSubmit();
    expect(component.submitDisabled()).toBe(true);
    expect(suppliersFacade.addSupplier).not.toHaveBeenCalled();
  });
});
