import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { readFileSync } from 'node:fs';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it, vi } from 'vitest';

import { AddCustomerOverlayComponent } from './add-customer-overlay.component';
import { AuthService } from '../../../core/auth/auth.service';
import { PartyGstLookupService } from '../../../core/services/party-gst-lookup.service';
import { CustomersFacade } from '../state/customers.facade';

let overlayRole = 'Owner';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AddCustomerOverlayComponent', () => {
  function setup(blockingMessage: string | null = null) {
    const facade = {
      submitting: signal(false),
      errorMessage: signal('errors.customers.addFailed'),
      localizedError: signal({
        messageKey: 'errors.customers.addFailed',
        params: {},
        correlationId: 'form-ref:123',
        fieldErrors: [{ field: 'gstin', messageKey: 'apiErrors.invalidField', params: {} }],
      }),
      clearError: vi.fn(),
      clearMutationStatus: vi.fn(),
      addCustomer: vi.fn(),
    } as unknown as CustomersFacade;

    TestBed.configureTestingModule({
      imports: [
        AddCustomerOverlayComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            'en-IN': JSON.parse(readFileSync('public/assets/i18n/en-IN.json', 'utf8')),
            'hi-IN': JSON.parse(readFileSync('public/assets/i18n/hi-IN.json', 'utf8')),
          },
          translocoConfig: {
            availableLangs: ['en-IN', 'hi-IN'],
            defaultLang: 'en-IN',
            reRenderOnLangChange: true,
          },
          preloadLangs: true,
        }),
      ],
      providers: [
        { provide: CustomersFacade, useValue: facade },
        { provide: PartyGstLookupService, useValue: { lookupRegistration: vi.fn() } },
        { provide: OperatingAccessHintService, useValue: {
          blockingMessage: signal(blockingMessage), scope: signal(null), checking: signal(false),
        } },
        {
          provide: AuthService,
          useValue: {
            session: () => ({
              activeShopId: 'shop-1',
              shops: [{ shopId: 'shop-1', role: overlayRole }],
            }),
          },
        },
      ],
    });

    const fixture = TestBed.createComponent(AddCustomerOverlayComponent);
    fixture.detectChanges();
    fixture.componentInstance.startDetails({ kind: 'manual' });
    fixture.detectChanges();

    return { fixture, component: fixture.componentInstance, facade };
  }

  it('links recognized server fields and displays a support reference', async () => {
    const { fixture } = setup();
    const dialog = document.querySelector('[role="dialog"]') as HTMLElement;
    const input = dialog.querySelector(
      'input[formcontrolname="gstin"]',
    ) as HTMLInputElement;
    expect(input.getAttribute('aria-invalid')).toBe('true');
    const description = input.getAttribute('aria-describedby');
    expect(description).toBeTruthy();
    expect(dialog.querySelector('#' + description)).toBeTruthy();
    expect(dialog.textContent).toContain('form-ref:123');
    const english = dialog.textContent;
    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    await fixture.whenStable();
    fixture.detectChanges();
    expect(dialog.textContent).not.toBe(english);
    expect(dialog.textContent).toContain('form-ref:123');
  });

  it('blocks submission and preserves the typed form after a refusal', () => {
    const { component, fixture, facade } = setup('billing.status.tradingAuthority.expired');
    const draft = { name: 'Prepared customer', phoneNumber: '+919812345678' };
    component.form.patchValue(draft);
    fixture.detectChanges();

    const submit = document.querySelector('[role="dialog"] button[type="submit"]') as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    component.onSubmit();
    expect(facade.addCustomer).not.toHaveBeenCalled();
    expect(component.form.getRawValue()).toMatchObject(draft);
  });

  it('defaults creditLimit to 0', () => {
    const { component } = setup();
    expect(component.form.controls.creditLimit.value).toBe(0);
  });

  it('submits payload with numeric creditLimit', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: ' Alice ',
      phoneNumber: '+919812345678',
      address: '',
      isActive: true,
      creditLimit: 0,
    });

    component.onSubmit();

    expect(facade.addCustomer).toHaveBeenCalledWith({
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: null,
      isActive: true,
      creditLimit: 0,
      creditPolicyMode: 'NoCredit',
      creditTermsDays: null,
      gstin: null,
      stateCode: null,
    });
  });

  it('keeps credit settings read-only for staff and sends no credit', () => {
    overlayRole = 'Staff';
    try {
      const { component, facade } = setup();
      component.form.patchValue({ name: 'Alice', phoneNumber: '+919812345678' });

      component.onSubmit();

      expect(component.canEditCredit()).toBe(false);
      expect(component.form.controls.creditLimit.disabled).toBe(true);
      expect(facade.addCustomer).toHaveBeenCalledWith(
        expect.objectContaining({
          creditLimit: 0,
          creditPolicyMode: 'NoCredit',
          creditTermsDays: null,
        }),
      );
    } finally {
      overlayRole = 'Owner';
    }
  });

  it('refuses an enforced policy without a limit, so zero never reads as unlimited', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Alice',
      phoneNumber: '+919812345678',
      creditLimit: 0,
      creditPolicyMode: 'Enforced',
    });

    component.onSubmit();

    expect(component.form.hasError('enforcedCreditRequiresLimit')).toBe(true);
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });

  it('submits an enforced policy with agreed terms', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Alice',
      phoneNumber: '+919812345678',
      creditLimit: 2000,
      creditPolicyMode: 'Enforced',
      creditTermsDays: 15,
    });

    component.onSubmit();

    expect(facade.addCustomer).toHaveBeenCalledWith(
      expect.objectContaining({
        creditLimit: 2000,
        creditPolicyMode: 'Enforced',
        creditTermsDays: 15,
      }),
    );
  });

  it('submits the GSTIN in capitals with its state', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Bharat Stores',
      phoneNumber: '+919811111111',
      address: '5 Market Lane',
      gstin: ' 29aagcb7383j1z4 ',
      stateCode: '29',
    });

    component.onSubmit();

    expect(facade.addCustomer).toHaveBeenCalledWith(
      expect.objectContaining({ gstin: '29AAGCB7383J1Z4', stateCode: '29' }),
    );
  });

  it('accepts a state without a GSTIN', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Walk-in Regular',
      phoneNumber: '+919811111111',
      stateCode: '27',
    });

    component.onSubmit();

    expect(facade.addCustomer).toHaveBeenCalledWith(
      expect.objectContaining({ gstin: null, stateCode: '27' }),
    );
  });

  it('rejects a GSTIN with a wrong check digit', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Bharat Stores',
      phoneNumber: '+919811111111',
      gstin: '29AAGCB7383J1Z5',
    });

    component.onSubmit();

    expect(component.form.hasError('gstinInvalid')).toBe(true);
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });

  it('rejects a GSTIN from a different state than the one chosen', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Bharat Stores',
      phoneNumber: '+919811111111',
      gstin: '29AAGCB7383J1Z4',
      stateCode: '27',
    });

    component.onSubmit();

    expect(component.form.hasError('gstinStateMismatch')).toBe(true);
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });

  it('includes the matching lookup ID and reviewed supplier fields in a dual create request', () => {
    const { component, facade } = setup();
    component.startDetails({
      kind: 'lookup',
      registration: {
        lookupId: 'lookup-customer',
        gstin: '29ABCDE1234F1ZW',
        legalName: 'Fresh Foods LLP',
        tradeName: 'Fresh Foods',
        status: 'Active',
        taxpayerType: 'Composition',
        address: {
          full: '42 MG Road', city: 'Bengaluru', district: null,
          state: 'Karnataka', stateCode: '29', pincode: '560001',
        },
        eInvoiceEnabled: null,
      },
    });
    expect(component.form.getRawValue()).toMatchObject({
      name: 'Fresh Foods',
      gstin: '29ABCDE1234F1ZW',
      address: '42 MG Road',
      registrationType: 'Composition',
      stateCode: '29',
      supplierCity: 'Bengaluru',
      supplierPin: '560001',
    });
    component.form.patchValue({ name: 'Fresh Foods Reviewed', phoneNumber: '+919811111111', alsoAddAsSupplier: true });

    component.onSubmit();

    expect(facade.addCustomer).toHaveBeenCalledWith(expect.objectContaining({
      name: 'Fresh Foods Reviewed',
      gstLookupId: 'lookup-customer',
      alsoAddAsSupplier: true,
      supplierCity: 'Bengaluru',
      supplierPin: '560001',
    }));

    component.form.controls.gstin.setValue('29ABCDE1234F2ZV');
    component.onSubmit();
    expect(facade.addCustomer).toHaveBeenCalledTimes(2);
    expect(vi.mocked(facade.addCustomer).mock.calls[1][0]).not.toHaveProperty('gstLookupId');

    component.startDetails({ kind: 'unregistered' });
    expect(component.form.getRawValue()).toMatchObject({
      name: 'Fresh Foods Reviewed', gstin: '', registrationType: 'Unregistered',
    });
    component.onSubmit();
    expect(vi.mocked(facade.addCustomer).mock.calls[2][0]).toMatchObject({
      gstin: null, registrationType: 'Unregistered', stateCode: '29',
    });
  });

  it('requires a supplier address, state, city and PIN when the owner chooses both roles', () => {
    const { component, facade } = setup();
    component.form.patchValue({ name: 'Fresh Foods', phoneNumber: '+919811111111', alsoAddAsSupplier: true });

    component.onSubmit();

    expect(component.form.errors).toMatchObject({
      supplierAddressRequired: true, supplierStateRequired: true, supplierCityRequired: true, supplierPinRequired: true,
    });
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });

  it('offers supplier creation to owners only', () => {
    overlayRole = 'Manager';
    try {
      const { component, facade } = setup();
      expect(component.canAddSupplier()).toBe(false);
      component.form.patchValue({ name: 'Fresh Foods', phoneNumber: '+919811111111', alsoAddAsSupplier: true });

      component.onSubmit();

      expect(facade.addCustomer).toHaveBeenCalledOnce();
      expect(vi.mocked(facade.addCustomer).mock.calls[0][0]).not.toHaveProperty('alsoAddAsSupplier');
    } finally {
      overlayRole = 'Owner';
    }
  });

  it('rejects negative creditLimit', () => {
    const { component, facade } = setup();
    component.form.patchValue({
      name: 'Alice',
      phoneNumber: '+919812345678',
      address: '',
      isActive: true,
      creditLimit: -1,
    });

    component.onSubmit();

    expect(component.form.invalid).toBe(true);
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });

  it('rejects credit limits with more than two decimal places', () => {
    const { component } = setup();
    component.form.controls.creditLimit.setValue(1.234);

    expect(component.form.controls.creditLimit.hasError('maxFractionDigits')).toBe(true);
  });

  it('rejects whitespace-only required customer fields', () => {
    const { component } = setup();
    component.form.patchValue({ name: '   ', phoneNumber: '   ' });

    expect(component.form.controls.name.hasError('required')).toBe(true);
    expect(component.form.controls.phoneNumber.hasError('required')).toBe(true);
  });

  it('re-applies GSTIN when re-looking up the same registration and warns on inactive status', () => {
    const { component, fixture, facade } = setup();
    const base = {
      lookupId: 'lookup-1',
      gstin: '29ABCDE1234F1ZW',
      legalName: 'Fresh Foods LLP',
      tradeName: 'Fresh Foods',
      status: 'Cancelled',
      taxpayerType: 'Composition Scheme',
      address: {
        full: '42 MG Road', city: 'Bengaluru', district: null,
        state: 'Karnataka', stateCode: '29', pincode: '560001',
      },
      eInvoiceEnabled: null,
    };
    component.startDetails({ kind: 'lookup', registration: base });
    fixture.detectChanges();

    expect(component.form.controls.registrationType.value).toBe('Composition');
    expect(component.inactiveLookupStatus()).toBe('Cancelled');
    expect(document.querySelector('[data-testid="gst-inactive-status"]')).not.toBeNull();

    component.form.controls.gstin.setValue('29ABCDE1234F2ZV');
    component.form.controls.phoneNumber.setValue('+919811111111');
    component.startDetails({ kind: 'lookup', registration: { ...base, lookupId: 'lookup-2' } });
    component.onSubmit();

    expect(component.form.controls.gstin.value).toBe('29ABCDE1234F1ZW');
    expect(facade.addCustomer).toHaveBeenCalledWith(expect.objectContaining({ gstLookupId: 'lookup-2' }));
  });

  it('blocks resubmission while GST lookup expired error is active', () => {
    const { component, facade } = setup();
    (facade.errorMessage as unknown as { set(value: string): void }).set('shops.createGst.expired');
    component.form.patchValue({ name: 'Alice', phoneNumber: '+919812345678' });

    expect(component.gstLookupExpired()).toBe(true);
    expect(component.submitDisabled()).toBe(true);
    component.onSubmit();
    expect(facade.addCustomer).not.toHaveBeenCalled();
  });
});
