/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import type { Signal } from '@angular/core';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Store } from '@ngrx/store';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { Subject, of } from 'rxjs';
import { vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { CreateShopOverlayComponent } from './create-shop-overlay.component';
import { ShopService, type ShopDetails } from '../services/shop.service';
import { ShopsActions } from '../state/shops.actions';
import {
  selectShopsErrorMessage,
  selectShopsSubmitting,
} from '../state/shops.selectors';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CreateShopOverlayComponent', () => {
  const dispatch = vi.fn();
  const lookupGstRegistration = vi.fn();
  const getShopDetails = vi.fn();
  const gstLookup = {
    lookupId: 'ec6b62b1-75a0-44c6-99ca-a3e2a905cd96',
    gstin: '29ABCDE1234F1ZW',
    legalName: 'Stationery India LLP',
    tradeName: 'Basavanagudi Stationery',
    status: 'Active',
    taxpayerType: 'Regular',
    address: {
      full: '24, 2nd Main Road, Basavanagudi',
      city: 'Bengaluru',
      district: 'Bengaluru Urban',
      state: 'Karnataka',
      stateCode: '29',
      pincode: '560004',
    },
    eInvoiceEnabled: false,
  };
  const isSubmittingSignal = signal(false);
  const errorSignal = signal('');
  const store = {
    dispatch,
    selectSignal: vi.fn((selector: unknown): Signal<unknown> => {
      if (selector === selectShopsSubmitting) {
        return isSubmittingSignal;
      }

      if (selector === selectShopsErrorMessage) {
        return errorSignal;
      }

      return signal(undefined);
    }),
  };

  function setup(
    startAtGst = false,
    options?: { readonly firstShop?: boolean; readonly canCreateAdditionalShop?: boolean; readonly accessStatus?: string },
  ): {
    component: CreateShopOverlayComponent;
    fixture: ReturnType<typeof TestBed.createComponent<CreateShopOverlayComponent>>;
  } {
    const firstShop = options?.firstShop ?? true;
    const scopeSignal = signal({ userId: 'user-1', shopId: 'shop-1', epoch: 1 });
    const sessionSignal = signal({ activeShopId: 'shop-1' });
    if (!firstShop) {
      getShopDetails.mockReturnValue(of({
        shopId: 'shop-1',
        setupAccess: {
          contractVersion: 1,
          shopId: 'shop-1',
          enforced: options?.accessStatus !== undefined && options.accessStatus !== 'ObserveOnly',
          status: options?.accessStatus ?? 'ObserveOnly',
          writableProfileFields: [],
          canPrepareTax: true,
          canSavePreferences: true,
          canEditOperatingSettings: true,
          hasOperatingAccess: options?.canCreateAdditionalShop ?? true,
          canCreateAdditionalShop: options?.canCreateAdditionalShop ?? true,
        },
      } as unknown as ShopDetails));
    }

    TestBed.configureTestingModule({
      imports: [
        CreateShopOverlayComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: Store, useValue: store },
        { provide: ShopService, useValue: { lookupGstRegistration, getShopDetails } },
        { provide: ShopContextService, useValue: { scope: scopeSignal } },
        { provide: AuthService, useValue: { session: sessionSignal } },
      ],
    });

    const fixture = TestBed.createComponent(CreateShopOverlayComponent);
    fixture.componentInstance.firstShop = firstShop;
    fixture.detectChanges();
    if (!startAtGst) {
      fixture.componentInstance.activeStep.set(1);
      fixture.detectChanges();
    }
    return { component: fixture.componentInstance, fixture };
  }

  beforeEach(() => {
    dispatch.mockReset();
    lookupGstRegistration.mockReset();
    getShopDetails.mockReset();
    store.selectSignal.mockClear();
    isSubmittingSignal.set(false);
    errorSignal.set('');
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  function click(fixture: ReturnType<typeof TestBed.createComponent<CreateShopOverlayComponent>>, testId: string): void {
    const control = document.querySelector<HTMLElement>(`[role="dialog"] [data-testid="${testId}"]`);
    expect(control).not.toBeNull();
    control?.click();
    fixture.detectChanges();
  }

  function enterGstin(fixture: ReturnType<typeof TestBed.createComponent<CreateShopOverlayComponent>>, value: string): void {
    const input = document.querySelector<HTMLInputElement>('[role="dialog"] #create-shop-lookup-gstin');
    expect(input).not.toBeNull();
    if (!input) {
      return;
    }
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function openGstinEntry(fixture: ReturnType<typeof TestBed.createComponent<CreateShopOverlayComponent>>): void {
    click(fixture, 'create-gst-registered');
    click(fixture, 'create-gst-continue');
  }

  it('starts first-shop creation with the GST choice and skips lookup for an unregistered shop', () => {
    const { component, fixture } = setup(true);

    expect(component.activeStep()).toBe(0);
    click(fixture, 'create-gst-unregistered');
    click(fixture, 'create-gst-continue');

    expect(component.activeStep()).toBe(1);
    expect(component.shopForm.controls.name.value).toBe('');
    expect(component.shopForm.controls.taxRegime.value).toBe('Unregistered');
    expect(lookupGstRegistration).not.toHaveBeenCalled();
  });

  it('prefills reviewed fields and sends the lookup ID with a matching GSTIN only after confirmation', () => {
    lookupGstRegistration.mockReturnValue(of(gstLookup));
    const { component, fixture } = setup(true);

    openGstinEntry(fixture);
    enterGstin(fixture, '29abcde1234f1zw');
    click(fixture, 'create-gst-find');

    expect(lookupGstRegistration).toHaveBeenCalledWith(gstLookup.gstin);
    expect(component.activeStep()).toBe(1);
    expect(component.shopForm.getRawValue()).toMatchObject({
      name: gstLookup.tradeName,
      address: gstLookup.address.full,
      city: gstLookup.address.city,
      state: gstLookup.address.state,
      pincode: gstLookup.address.pincode,
      stateCode: gstLookup.address.stateCode,
    });
    expect(component.shopForm.controls.legalName.value).toBe(gstLookup.legalName);
    expect(component.shopForm.controls.gstNumber.value).toBe(gstLookup.gstin);
    expect(component.shopForm.controls.eInvoiceStatus.value).toBe('');

    component.continueToTax();
    fixture.detectChanges();
    expect(document.querySelector('#create-shop-einvoice-source')).not.toBeNull();
    component.submit();
    expect(createDispatched()).toBe(false);

    component.shopForm.controls.name.setValue('Reviewed Trading Name');
    component.shopForm.controls.eInvoiceStatus.setValue('BelowThreshold');
    component.submit();

    expect(dispatch).toHaveBeenCalledWith(expect.objectContaining({
      type: ShopsActions.createShopRequested.type,
      payload: expect.objectContaining({ gstLookupId: gstLookup.lookupId, name: 'Reviewed Trading Name' }),
    }));
  });

  it('replaces reviewed provider fields when the owner looks up a different registration', () => {
    const anotherRegistration = {
      ...gstLookup,
      lookupId: '316cc1c6-f620-43e3-b069-530ebbd0d763',
      gstin: '27AAPFU0939F1ZV',
      tradeName: 'Pune Stationery',
      address: { ...gstLookup.address, city: 'Pune', state: 'Maharashtra', stateCode: '27' },
    };
    lookupGstRegistration.mockReturnValueOnce(of(gstLookup)).mockReturnValueOnce(of(anotherRegistration));
    const { component, fixture } = setup(true);

    openGstinEntry(fixture);
    enterGstin(fixture, gstLookup.gstin);
    click(fixture, 'create-gst-find');
    component.shopForm.controls.name.setValue('Reviewed Bengaluru shop');
    component.shopForm.controls.name.markAsDirty();
    component.shopForm.controls.eInvoiceStatus.setValue('Exempt');
    click(fixture, 'create-step-gst');
    openGstinEntry(fixture);
    enterGstin(fixture, anotherRegistration.gstin);
    click(fixture, 'create-gst-find');

    expect(component.shopForm.controls.name.value).toBe(anotherRegistration.tradeName);
    expect(component.shopForm.controls.city.value).toBe(anotherRegistration.address.city);
    expect(component.shopForm.controls.stateCode.value).toBe(anotherRegistration.address.stateCode);
    expect(component.shopForm.controls.eInvoiceStatus.value).toBe('');
    expect(component.matchingLookup()?.lookupId).toBe(anotherRegistration.lookupId);
  });

  it('requires the owner to reconfirm e-invoicing when an assisted GSTIN changes', () => {
    lookupGstRegistration.mockReturnValue(of(gstLookup));
    const { component, fixture } = setup(true);
    openGstinEntry(fixture);
    enterGstin(fixture, gstLookup.gstin);
    click(fixture, 'create-gst-find');
    component.continueToTax();
    fixture.detectChanges();

    const controls = component.shopForm.controls;
    controls.eInvoiceStatus.setValue('Exempt');
    controls.gstNumber.setValue(gstLookup.gstin.toLowerCase());
    expect(controls.eInvoiceStatus.value).toBe('Exempt');
    controls.gstNumber.setValue('27AAPFU0939F1ZV');
    fixture.detectChanges();

    expect(controls.eInvoiceStatus.value).toBe('');
    expect(component.matchingLookup()).toBeNull();
    expect(document.querySelector('#create-shop-einvoice-source')).toBeNull();
  });

  it('lets a registered owner choose manual entry while a lookup is in flight', () => {
    const reply = new Subject<typeof gstLookup>();
    lookupGstRegistration.mockReturnValue(reply);
    const { component, fixture } = setup(true);

    openGstinEntry(fixture);
    enterGstin(fixture, gstLookup.gstin);
    click(fixture, 'create-gst-find');
    click(fixture, 'create-gst-manual');
    reply.next(gstLookup);

    expect(component.activeStep()).toBe(1);
    expect(component.shopForm.controls.name.value).toBe('');
    expect(reply.observed).toBe(false);
  });

  it('does not submit when required fields are missing', () => {
    const { component } = setup();

    component.shopForm.controls.name.setValue('');
    component.shopForm.controls.address.setValue('');
    component.shopForm.controls.city.setValue('');
    component.shopForm.controls.state.setValue('');
    component.shopForm.controls.pincode.setValue('');

    component.submit();

    expect(component.shopForm.touched).toBe(true);
    expect(dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: ShopsActions.createShopRequested.type }),
    );
  });

  it('dispatches create action with trimmed values and blank optionals omitted', () => {
    const { component } = setup();

    component.shopForm.controls.name.setValue('  Main Shop  ');
    component.shopForm.controls.address.setValue('  42 MG Road  ');
    component.shopForm.controls.city.setValue('  Bengaluru  ');
    component.shopForm.controls.state.setValue('  Karnataka  ');
    component.shopForm.controls.pincode.setValue('  560001  ');
    component.shopForm.controls.contactPerson.setValue('   ');
    component.shopForm.controls.mobileNumber.setValue('  ');
    component.shopForm.controls.gstNumber.setValue('');
    component.shopForm.controls.stateCode.setValue('29');
    component.shopForm.controls.taxRegime.setValue('Unregistered');

    component.submit();

    expect(dispatch).toHaveBeenCalledWith(ShopsActions.clearError());
    expect(dispatch).toHaveBeenCalledWith(ShopsActions.clearMutationStatus());
    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.createShopRequested({
        payload: {
          name: 'Main Shop',
          address: '42 MG Road',
          city: 'Bengaluru',
          state: 'Karnataka',
          pincode: '560001',
          contactPerson: undefined,
          mobileNumber: undefined,
          gstNumber: undefined,
          taxProfile: {
            legalName: null,
            stateCode: '29',
            taxRegime: 'Unregistered',
            invoiceSeriesCode: 'A',
            creditNoteSeriesCode: 'CN',
            eInvoiceStatus: null,
          },
        },
      }),
    );
  });

  function fillShopDetails(component: CreateShopOverlayComponent): void {
    component.shopForm.controls.name.setValue('Main Shop');
    component.shopForm.controls.address.setValue('42 MG Road');
    component.shopForm.controls.city.setValue('Pune');
    component.shopForm.controls.state.setValue('Maharashtra');
    component.shopForm.controls.pincode.setValue('411001');
  }

  function createDispatched(): boolean {
    return dispatch.mock.calls.some(([action]) => action.type === ShopsActions.createShopRequested.type);
  }

  it('does not create a shop until the GST state and registration type are chosen', () => {
    const { component } = setup();
    fillShopDetails(component);

    component.submit();

    expect(component.shopForm.controls.stateCode.hasError('required')).toBe(true);
    expect(component.shopForm.controls.taxRegime.hasError('required')).toBe(true);
    expect(createDispatched()).toBe(false);
  });

  it('sends a regular registration with its e-invoicing answer and the GSTIN at the top level', () => {
    const { component } = setup();
    fillShopDetails(component);
    component.shopForm.patchValue({
      legalName: '  Main Traders LLP  ',
      stateCode: '27',
      taxRegime: 'Regular',
      gstNumber: ' 27aapfu0939f1zv ',
      eInvoiceStatus: 'BelowThreshold',
      invoiceSeriesCode: 'b',
    });

    component.submit();

    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.createShopRequested({
        payload: {
          name: 'Main Shop',
          address: '42 MG Road',
          city: 'Pune',
          state: 'Maharashtra',
          pincode: '411001',
          contactPerson: undefined,
          mobileNumber: undefined,
          gstNumber: '27AAPFU0939F1ZV',
          taxProfile: {
            legalName: 'Main Traders LLP',
            stateCode: '27',
            taxRegime: 'Regular',
            invoiceSeriesCode: 'B',
            creditNoteSeriesCode: 'CN',
            eInvoiceStatus: 'BelowThreshold',
          },
        },
      }),
    );
  });

  it('asks whether e-invoicing applies only for a regular registration', () => {
    const { component, fixture } = setup();
    fillShopDetails(component);
    component.shopForm.patchValue({ stateCode: '27', taxRegime: 'Regular', gstNumber: '27AAPFU0939F1ZV' });
    fixture.detectChanges();

    expect(document.querySelector('[role="dialog"] #create-shop-einvoice')).not.toBeNull();
    component.submit();
    expect(component.shopForm.hasError('eInvoiceStatusRequired')).toBe(true);
    expect(createDispatched()).toBe(false);

    component.shopForm.patchValue({ taxRegime: 'Composition' });
    fixture.detectChanges();
    expect(document.querySelector('[role="dialog"] #create-shop-einvoice')).toBeNull();
    component.submit();
    expect(createDispatched()).toBe(true);
  });

  it('refuses a GSTIN with a wrong check digit or from another state', () => {
    const { component } = setup();
    fillShopDetails(component);
    component.shopForm.patchValue({ stateCode: '27', taxRegime: 'Composition', gstNumber: '27AAPFU0939F1ZW' });

    component.submit();
    expect(component.shopForm.controls.gstNumber.hasError('gstinChecksum')).toBe(true);

    component.shopForm.controls.gstNumber.setValue('29AAGCB7383J1Z4');
    component.submit();
    expect(component.shopForm.hasError('gstinStateMismatch')).toBe(true);

    component.shopForm.controls.gstNumber.setValue('');
    component.submit();
    expect(component.shopForm.hasError('gstinRequired')).toBe(true);
    expect(createDispatched()).toBe(false);
  });

  it('refuses a GSTIN for a shop not registered under GST', () => {
    const { component } = setup();
    fillShopDetails(component);
    component.shopForm.patchValue({ stateCode: '27', taxRegime: 'Unregistered', gstNumber: '27AAPFU0939F1ZV' });

    component.submit();

    expect(component.shopForm.hasError('gstinNotAllowed')).toBe(true);
    expect(createDispatched()).toBe(false);
  });

  it('does not submit when gstNumber is present but invalid', () => {
    const { component } = setup();

    component.shopForm.controls.name.setValue('Main Shop');
    component.shopForm.controls.address.setValue('42 MG Road');
    component.shopForm.controls.city.setValue('Bengaluru');
    component.shopForm.controls.state.setValue('Karnataka');
    component.shopForm.controls.pincode.setValue('560001');
    component.shopForm.controls.gstNumber.setValue('123');

    component.submit();

    expect(component.shopForm.controls.gstNumber.invalid).toBe(true);
    expect(dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: ShopsActions.createShopRequested.type }),
    );
  });

  it('emits closeRequested when close button is clicked', () => {
    const { component } = setup();
    const closeSpy = vi.fn();

    component.closeRequested.subscribe(closeSpy);
    component.onClose();

    expect(closeSpy).toHaveBeenCalledTimes(1);
  });

  it('rejects whitespace-only required shop fields', () => {
    const { component } = setup();
    component.shopForm.patchValue({
      name: '   ',
      address: '   ',
      city: '   ',
      state: '   ',
      pincode: '   ',
    });

    expect(component.shopForm.invalid).toBe(true);
    expect(component.shopForm.controls.name.hasError('required')).toBe(true);
  });

  it('guides through basics to GST step and syncs state name to GST state code', () => {
    const { component } = setup();

    component.continueToTax();
    expect(component.activeStep()).toBe(1);
    expect(component.shopForm.controls.name.touched).toBe(true);

    fillShopDetails(component);
    component.continueToTax();

    expect(component.activeStep()).toBe(2);
    expect(component.shopForm.controls.stateCode.value).toBe('27');
  });

  it('hides GSTIN when unregistered is selected via choice card and clears previous GSTIN', () => {
    const { component, fixture } = setup();
    component.selectRegime('Regular');
    component.shopForm.controls.gstNumber.setValue('27AAPFU0939F1ZV');
    fixture.detectChanges();
    expect(document.querySelector('#shop-gst')).not.toBeNull();

    component.selectRegime('Unregistered');
    fixture.detectChanges();
    expect(component.shopForm.controls.gstNumber.value).toBe('');
    expect(document.querySelector('#shop-gst')).toBeNull();
  });

  it('falls back to district for city, bounds long address, and maps Composition Taxpayer', () => {
    const { component } = setup(true);
    component.startBasics({
      kind: 'lookup',
      registration: {
        lookupId: 'lookup-comp',
        gstin: '29ABCDE1234F1ZW',
        legalName: 'District Traders LLP',
        tradeName: 'District Traders',
        status: 'Active',
        taxpayerType: 'Composition Taxpayer',
        address: {
          full: 'A'.repeat(350),
          city: null,
          district: 'Bengaluru Urban',
          state: 'Karnataka',
          stateCode: '29',
          pincode: '560004',
        },
        eInvoiceEnabled: null,
      },
    });

    expect(component.shopForm.controls.city.value).toBe('Bengaluru Urban');
    expect(component.shopForm.controls.address.value.length).toBe(320);
    expect(component.shopForm.controls.address.valid).toBe(true);
    expect(component.shopForm.controls.taxRegime.value).toBe('Composition');
  });

  it('uses the same GST start, lookup prefill, and back navigation for additional shops', () => {
    lookupGstRegistration.mockReturnValue(of(gstLookup));
    const { component, fixture } = setup(true, { firstShop: false });

    expect(component.activeStep()).toBe(0);
    expect(document.querySelector('[role="dialog"] [data-testid="create-step-gst"]')).not.toBeNull();

    openGstinEntry(fixture);
    enterGstin(fixture, gstLookup.gstin);
    click(fixture, 'create-gst-find');

    expect(lookupGstRegistration).toHaveBeenCalledWith(gstLookup.gstin);
    expect(component.activeStep()).toBe(1);
    expect(component.shopForm.controls.name.value).toBe(gstLookup.tradeName);

    click(fixture, 'create-step-gst');
    expect(component.activeStep()).toBe(0);

    openGstinEntry(fixture);
    enterGstin(fixture, gstLookup.gstin);
    click(fixture, 'create-gst-find');
    component.continueToTax();
    component.shopForm.controls.eInvoiceStatus.setValue('BelowThreshold');
    component.submit();

    expect(dispatch).toHaveBeenCalledWith(expect.objectContaining({
      type: ShopsActions.createShopRequested.type,
      payload: expect.objectContaining({ gstLookupId: gstLookup.lookupId, gstNumber: gstLookup.gstin }),
    }));
  });

  it('shows the licence status notice and blocks step 0 when an additional shop cannot be created', () => {
    const { component } = setup(true, { firstShop: false, canCreateAdditionalShop: false, accessStatus: 'Pending' });

    expect(component.activeStep()).toBe(0);
    expect(component.canCreate()).toBe(false);
    expect(document.querySelector('[role="dialog"] .create-shop-notice')).not.toBeNull();
    const form = document.querySelector<HTMLFormElement>('[role="dialog"] form');
    expect(form?.hasAttribute('inert')).toBe(true);
    const continueButton = document.querySelector<HTMLButtonElement>('[role="dialog"] [data-testid="create-gst-continue"]');
    expect(continueButton?.disabled).toBe(true);
  });
});
