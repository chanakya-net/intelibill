import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import type { Supplier } from '../services/supplier.service';
import { SuppliersFacade } from '../state/suppliers.facade';
import { SuppliersPageComponent } from './suppliers-page.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SuppliersPageComponent', () => {
  const blockingMessage = signal<string | null>(null);
  const access = { blockingMessage, scope: signal(null), checking: signal(false) };

  const suppliersSignal = signal<Supplier[]>([
    {
      supplierId: 's1',
      name: 'Fresh Foods',
      contactPersonName: 'Ramesh',
      contactPersonPhone: '+919999999999',
      address: '42 MG Road',
      city: 'Bengaluru',
      stateCode: '29', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null, stateName: 'Karnataka',
      pin: '560001',
      isSystem: false,
      isActive: true,
      isPreferred: true,
      balanceDue: 0,
    },
  ]);
  const loadingSignal = signal(false);
  const errorSignal = signal('');
  const lastMutationTypeSignal = signal<'add-supplier' | 'edit-supplier' | 'make-payment' | null>(
    null,
  );
  const lastMutationSucceededSignal = signal(false);

  const suppliersFacade = {
    summary: signal({
      totalSuppliers: 500,
      activeSuppliers: 400,
      preferredSuppliers: 3,
      pendingPayables: 900,
    }),
    totalCount: signal(41),
    query: signal({ pageNumber: 3, pageSize: 20 }),
    loadDirectory: vi.fn(),
    suppliers: suppliersSignal,
    isLoading: loadingSignal,
    errorMessage: errorSignal,
    lastMutationType: lastMutationTypeSignal,
    lastMutationSucceeded: lastMutationSucceededSignal,
    load: vi.fn(),
    clearError: vi.fn(),
    clearMutationStatus: vi.fn(),
  };

  const sessionSignal = signal({
    accessToken: 'access-token',
    refreshToken: 'refresh-token',
    accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
    refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
    rememberMe: true,
    user: {
      id: 'owner-1',
      email: 'owner@test.com',
      phoneNumber: null,
      firstName: 'Owner',
      lastName: 'One',
    },
    activeShopId: 'shop-1',
    shops: [
      { shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null },
    ],
  });

  const authService = {
    session: sessionSignal,
  };

  beforeEach(() => {
    blockingMessage.set(null);
    suppliersFacade.load.mockReset();
    suppliersFacade.clearError.mockReset();
    suppliersFacade.clearMutationStatus.mockReset();
    suppliersSignal.set([
      {
        supplierId: 's1',
        name: 'Fresh Foods',
        contactPersonName: 'Ramesh',
        contactPersonPhone: '+919999999999',
        address: '42 MG Road',
        city: 'Bengaluru',
        stateCode: '29', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null, stateName: 'Karnataka',
        pin: '560001',
        isSystem: false,
        isActive: true,
        isPreferred: true,
        balanceDue: 0,
      },
    ]);
    loadingSignal.set(false);
    errorSignal.set('');
    lastMutationTypeSignal.set(null);
    lastMutationSucceededSignal.set(false);

    TestBed.configureTestingModule({
      imports: [
        SuppliersPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: SuppliersFacade, useValue: suppliersFacade },
        { provide: AuthService, useValue: authService },
        { provide: OperatingAccessHintService, useValue: access },
      ],
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('uses full-shop cards for a one-row page', () => {
    const component = TestBed.createComponent(SuppliersPageComponent).componentInstance;
    expect(component.totalSuppliers()).toBe(500);
    expect(component.pendingPayables()).toBe(900);
  });

  it('loads suppliers on init', () => {
    TestBed.createComponent(SuppliersPageComponent);

    expect(suppliersFacade.loadDirectory).toHaveBeenCalledWith(
      expect.objectContaining({ includeSystem: false, pageNumber: 1, pageSize: 20 }),
    );
  });

  it('closes add overlay on successful add mutation', () => {
    const fixture = TestBed.createComponent(SuppliersPageComponent);
    const component = fixture.componentInstance;

    component.onOpenAddSupplier();
    expect(component.showAddSupplierOverlay()).toBe(true);

    lastMutationTypeSignal.set('add-supplier');
    lastMutationSucceededSignal.set(true);
    fixture.detectChanges();

    expect(component.showAddSupplierOverlay()).toBe(false);
    expect(suppliersFacade.clearMutationStatus).toHaveBeenCalled();
  });

  it('keeps the current directory query after payment success without a second page-one refresh', () => {
    const fixture = TestBed.createComponent(SuppliersPageComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();
    component.onOpenMakePayment(suppliersSignal()[0]);
    component.onDirectoryPage({ page: 3, rows: 20 });
    suppliersFacade.loadDirectory.mockClear();
    lastMutationTypeSignal.set('make-payment');
    lastMutationSucceededSignal.set(true);
    fixture.detectChanges();
    expect(component.showMakePaymentOverlay()).toBe(false);
    expect(suppliersFacade.loadDirectory).not.toHaveBeenCalled();
    expect(component.directoryQuery().pageNumber).toBe(3);
  });

  it('allows editing only for owner role', () => {
    const fixture = TestBed.createComponent(SuppliersPageComponent);
    const component = fixture.componentInstance;

    expect(component.canManageSuppliers()).toBe(true);

    sessionSignal.set({
      ...sessionSignal(),
      shops: [
        { shopId: 'shop-1', shopName: 'Main', role: 'Manager', isDefault: true, lastUsedAt: null },
      ],
    });

    expect(component.canManageSuppliers()).toBe(false);
  });

  it('blocks opening an add draft while keeping directory and payment access', () => {
    blockingMessage.set('billing.status.tradingAuthority.pending');
    const component = TestBed.createComponent(SuppliersPageComponent).componentInstance;

    component.onOpenAddSupplier();

    expect(component.showAddSupplierOverlay()).toBe(false);
    expect(component.userSuppliers()).toEqual(suppliersSignal());
    expect(component.canMakePayment()).toBe(true);
  });
});
