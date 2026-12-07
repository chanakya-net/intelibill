import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AddSupplierOverlayComponent } from './add-supplier-overlay.component';
import { SuppliersFacade } from '../state/suppliers.facade';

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
        { provide: OperatingAccessHintService, useValue: access },
      ],
    });

    const fixture = TestBed.createComponent(AddSupplierOverlayComponent);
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
});
