import type { Signal } from '@angular/core';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { Store } from '@ngrx/store';
import { BehaviorSubject, of } from 'rxjs';
import { vi } from 'vitest';

import type { UserShop } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { NetworkStatusService } from '../../../core/services/network-status.service';
import type { OfflineSalesDeviceSettings } from '../../../core/storage/offline-sales-device-settings.storage';
import {
  OfflineSalesDeviceSettingsStorage,
} from '../../../core/storage/offline-sales-device-settings.storage';
import { knownExpiryPolicyProviders } from '../../../../tests/expiry/expiry-policy.providers';
import { OfflineSalesDeviceEnablementService } from '../../sales/services/offline-sales-device-enablement.service';
import { ShopOverlayTriggersService } from '../services/shop-overlay-triggers.service';
import { ShopPurchaseBasisService } from '../services/shop-purchase-basis.service';
import { ShopTallySettingsService } from '../services/shop-tally-settings.service';
import { ShopTillSettingsService } from '../services/shop-till-settings.service';
import type { ShopDetailsDto } from '../services/shop.service';
import { ShopsActions } from '../state/shops.actions';
import {
  selectSelectedShopDetails,
  selectShops,
  selectShopsErrorMessage,
  selectShopsLastMutationSucceeded,
  selectShopsLastMutationType,
  selectShopsLoadingDetails,
  selectShopsSubmitting,
} from '../state/shops.selectors';
import { ShopSettingsPageComponent } from './shop-settings-page.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShopSettingsPageComponent', () => {
  const dispatch = vi.fn();
  const shopsSignal = signal<readonly UserShop[]>([
    { shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null },
    { shopId: 'shop-2', shopName: 'Branch', role: 'Manager', isDefault: false, lastUsedAt: null },
    { shopId: 'shop-3', shopName: 'Outlet', role: 'Staff', isDefault: false, lastUsedAt: null },
  ]);
  const isSubmittingSignal = signal(false);
  const isLoadingDetailsSignal = signal(false);
  const errorSignal = signal('');
  const lastMutationTypeSignal = signal<
    'create' | 'update' | 'update-bank-details' | 'update-tax-profile' | 'set-default' | null
  >(null);
  const lastMutationSucceededSignal = signal(false);
  const selectedDetailsSignal = signal<ShopDetailsDto | null>(null);
  const queryParams$ = new BehaviorSubject(convertToParamMap({}));

  const store = {
    dispatch,
    selectSignal: vi.fn((selector: unknown): Signal<unknown> => {
      if (selector === selectShops) return shopsSignal;
      if (selector === selectShopsSubmitting) return isSubmittingSignal;
      if (selector === selectShopsLoadingDetails) return isLoadingDetailsSignal;
      if (selector === selectShopsErrorMessage) return errorSignal;
      if (selector === selectSelectedShopDetails) return selectedDetailsSignal;
      if (selector === selectShopsLastMutationType) return lastMutationTypeSignal;
      if (selector === selectShopsLastMutationSucceeded) return lastMutationSucceededSignal;
      return signal(undefined);
    }),
  };

  function baseDetails(overrides: Partial<ShopDetailsDto> = {}, hasOperatingAccess = true): ShopDetailsDto {
    return {
      shopId: 'shop-1',
      setupAccess: {
        contractVersion: 1,
        shopId: 'shop-1',
        status: 'ObserveOnly',
        enforced: false,
        writableProfileFields: [
          'name',
          'address',
          'city',
          'state',
          'pincode',
          'contactPerson',
          'mobileNumber',
          'gstNumber',
        ],
        canPrepareTax: true,
        canSavePreferences: true,
        canEditOperatingSettings: hasOperatingAccess,
        hasOperatingAccess,
        canCreateAdditionalShop: true,
      },
      name: 'Main',
      address: '42 MG Road',
      city: 'Bengaluru',
      state: 'Karnataka',
      pincode: '560001',
      contactPerson: 'Chandra',
      mobileNumber: '9876543210',
      gstNumber: '29AAGCB7383J1Z4',
      bankName: 'SBI',
      bankAccountNumber: '1234567890',
      bankAccountType: 'Current',
      ifscCode: 'SBIN0001234',
      accountHolderName: 'Main Shop',
      logoUrl: null,
      members: [],
      taxProfile: {
        legalName: null,
        stateCode: '29',
        taxRegime: 'Regular',
        invoiceSeriesCode: 'A',
        eInvoiceStatus: 'BelowThreshold',
        eInvoiceAttestedAt: null,
      },
      ...overrides,
    };
  }

  function setup(initialQuery: Record<string, string> = {}) {
    queryParams$.next(convertToParamMap(initialQuery));
    TestBed.configureTestingModule({
      imports: [ShopSettingsPageComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: queryParams$.asObservable() } },
        ...knownExpiryPolicyProviders(),
        { provide: AuthService, useValue: { session: signal({ activeShopId: 'shop-1', shops: shopsSignal() }) } },
        {
          provide: ShopContextService,
          useValue: { scope: signal({ shopId: 'shop-1', epoch: 1 }), dataRestricted: signal(false) },
        },
        {
          provide: ShopPurchaseBasisService,
          useValue: { load: () => of({ supplierPayableBasisSince: null, inventoryCostBasisSince: null }) },
        },
        {
          provide: ShopTallySettingsService,
          useValue: {
            activeShopId: () => 'shop-1',
            scopeIdentity: () => 'owner:shop-1:1',
            role: () => 'owner',
            get: () => of({ shopId: 'shop-1', companyName: null, version: 0 }),
          },
        },
        {
          provide: ShopTillSettingsService,
          useValue: {
            activeShopId: () => 'shop-1',
            scopeIdentity: () => 'owner:shop-1:1',
            role: () => 'owner',
            read: () =>
              of({
                shopId: 'shop-1',
                available: false,
                enabled: false,
                version: 0,
                openSessionCount: 0,
                awaitingReviewCount: 0,
                pendingOfflineCount: 0,
              }),
          },
        },
        { provide: Store, useValue: store },
        {
          provide: NetworkStatusService,
          useValue: {
            isOnline: signal(true),
            canReachApi: signal(true),
            checkConnectivity: vi.fn(async () => {}),
          },
        },
        {
          provide: OfflineSalesDeviceSettingsStorage,
          useValue: {
            saved: signal<OfflineSalesDeviceSettings | null>(null),
            loadSettings: vi.fn(() => null),
            updateSettings: vi.fn(),
          },
        },
        { provide: OfflineSalesDeviceEnablementService, useValue: { step: signal('idle') } },
      ],
    });
    const fixture = TestBed.createComponent(ShopSettingsPageComponent);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance };
  }

  beforeEach(() => {
    dispatch.mockReset();
    isSubmittingSignal.set(false);
    isLoadingDetailsSignal.set(false);
    errorSignal.set('');
    lastMutationTypeSignal.set(null);
    lastMutationSucceededSignal.set(false);
    selectedDetailsSignal.set(baseDetails());
  });

  afterEach(() => TestBed.resetTestingModule());

  it('loads the active shop on init and honours deep-linked tab query params', () => {
    const { component } = setup({ tab: 'tax' });

    expect(component.selectedShopId()).toBe('shop-1');
    expect(component.activeTab()).toBe('tax');
    expect(dispatch).toHaveBeenCalledWith(ShopsActions.selectShop({ shopId: 'shop-1' }));
    expect(dispatch).toHaveBeenCalledWith(ShopsActions.loadShopDetailsRequested({ shopId: 'shop-1' }));
  });

  it('connects every tab to its panel and exposes only the selected panel', () => {
    const { fixture } = setup({ tab: 'accounting' });
    const page: HTMLElement = fixture.nativeElement;
    const tabs = page.querySelectorAll('[role="tab"]');
    expect(tabs.length).toBe(6);
    for (const tab of tabs) {
      const panel = page.querySelector<HTMLElement>('#' + tab.getAttribute('aria-controls'));
      expect(panel?.getAttribute('aria-labelledby')).toBe(tab.id);
      expect(panel?.hidden).toBe(tab.getAttribute('aria-selected') !== 'true');
    }
    expect(page.querySelectorAll('[role="tabpanel"]:not([hidden])')).toHaveLength(1);
  });

  it('keeps tills and expiry separate from purchase accounting and Tally on deep links', () => {
    const { fixture } = setup({ tab: 'operations' });
    const page: HTMLElement = fixture.nativeElement;
    expect(page.querySelector('app-shop-till-settings')).not.toBeNull();
    expect(page.querySelector('app-expiry-policy-form')).not.toBeNull();
    expect(page.querySelector('app-shop-purchase-basis, app-shop-tally-settings')).toBeNull();

    queryParams$.next(convertToParamMap({ tab: 'accounting' }));
    fixture.detectChanges();
    expect(page.querySelector('app-shop-till-settings, app-expiry-policy-form')).toBeNull();
    expect(page.querySelector('app-shop-purchase-basis')).not.toBeNull();
    expect(page.querySelector('app-shop-tally-settings')).not.toBeNull();
  });

  it.each(['operations', 'accounting'])('hides %s settings without operating access', (tab) => {
    selectedDetailsSignal.set(baseDetails({}, false));
    const { fixture } = setup({ tab });
    const page: HTMLElement = fixture.nativeElement;
    expect(page.querySelector('.shop-settings-notice')).not.toBeNull();
    expect(page.querySelector('.settings-row-card')).toBeNull();
  });

  it('switches shop selection and loads new shop details', () => {
    const { component } = setup();
    dispatch.mockClear();

    component.form.controls.shopId.setValue('shop-2');
    component.onShopSelectionChange();

    expect(component.selectedShopId()).toBe('shop-2');
    expect(component.isSelectedShopOwner()).toBe(false);
    expect(component.isSelectedShopOwnerOrManager()).toBe(true);
    expect(dispatch).toHaveBeenCalledWith(ShopsActions.loadShopDetailsRequested({ shopId: 'shop-2' }));
  });

  it('submits profile updates for owners and rejects non-owners', () => {
    const { component } = setup();
    dispatch.mockClear();

    component.onBasicInfoFormChange({
      name: 'Main Updated',
      address: '42 MG Road',
      city: 'Bengaluru',
      state: 'Karnataka',
      pincode: '560001',
      contactPerson: 'Chandra',
      mobileNumber: '9876543210',
    });
    component.onSubmitProfile();

    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.updateShopRequested({
        shopId: 'shop-1',
        payload: expect.objectContaining({ name: 'Main Updated' }),
      }),
    );

    component.form.controls.shopId.setValue('shop-2');
    component.onShopSelectionChange();
    dispatch.mockClear();

    component.onSubmitProfile();
    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.updateShopFailed({ errorMessage: 'errors.shops.onlyOwnersCanUpdate' }),
    );
  });

  it('submits tax profile and bank details independently', () => {
    const { component } = setup({ tab: 'bank' });
    dispatch.mockClear();

    component.bankForm.patchValue({
      bankName: 'HDFC',
      accountNumber: '9988776655',
      accountType: 'Current',
      ifscCode: 'HDFC0001234',
      accountHolderName: 'Main Shop',
    });
    component.onSaveBankDetails();

    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.updateShopBankDetailsRequested({
        shopId: 'shop-1',
        payload: expect.objectContaining({ bankName: 'HDFC', ifscCode: 'HDFC0001234' }),
      }),
    );

    dispatch.mockClear();
    component.onSaveTaxProfile({
      legalName: null,
      stateCode: '29',
      taxRegime: 'Unregistered',
      gstNumber: null,
      invoiceSeriesCode: 'A',
      eInvoiceStatus: null,
    });
    expect(dispatch).toHaveBeenCalledWith(
      ShopsActions.updateShopTaxProfileRequested({
        shopId: 'shop-1',
        payload: expect.objectContaining({ taxRegime: 'Unregistered' }),
      }),
    );
  });

  it('triggers the add-shop overlay request from page header action', () => {
    const { component } = setup();
    const triggers = TestBed.inject(ShopOverlayTriggersService);
    const before = triggers.openCreateShopTick();

    component.onAddShopRequested();

    expect(triggers.openCreateShopTick()).toBe(before + 1);
  });
});
