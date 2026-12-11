import { SupplierService } from '../../suppliers/services/supplier.service';
import { supplierOptionLabel } from '../../../shared/models/party-directory.models';
import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of, Subject } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import {
  PurchaseOrderDraftIndexedDbService,
  type PurchaseOrderDraftRecord,
} from '../../../core/storage/purchase-order-draft-indexeddb.service';
import { InventoryService } from '../../inventory/services/inventory.service';
import { SuppliersFacade } from '../../suppliers/state/suppliers.facade';
import type { PurchaseOrderDetail } from '../services/purchase-order.service';
import { PurchaseOrdersFacade } from '../state/purchase-orders.facade';
import { PurchaseOrderBuilderPageComponent } from './purchase-order-builder-page.component';

beforeEach(() => {
  TestBed.configureTestingModule({
    providers: [{ provide: LocalizationService, useValue: { currentLanguage: () => 'en-IN' } }],
  });
});

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('PurchaseOrderBuilderPageComponent', () => {
  const selectedOrder = signal<PurchaseOrderDetail | null>(null);
  const suppliers = signal<readonly SupplierStub[]>([]);
  const session = signal({ activeShopId: 'shop-1' });
  const canManagePurchaseOrders = signal(true);
  const records = new Map<string, PurchaseOrderDraftRecord>();
  const localizedError = signal<LocalizedError | undefined>(undefined);
  const facade = {
    localizedError,
    selectedOrder,
    isSubmitting: signal(false),
    errorMessage: signal(''),
    loadDetail: vi.fn(),
    updateDraft: vi.fn(),
    createDraft: vi.fn(),
    placeOrder: vi.fn(),
    clearDetail: vi.fn(),
  };
  const supplierService = {
    getDirectory: vi.fn(() => of({ items: suppliers().filter((x) => x.isActive && !x.isSystem) })),
    getSupplier: vi.fn((id: string) =>
      of({ supplierId: id, name: 'Acme Traders', isActive: true, isSystem: false }),
    ),
  };
  const suppliersFacade = {
    suppliers,
    load: vi.fn(),
  };
  const storage = {
    loadDraft: vi.fn(async (shopId: string) => records.get(shopId) ?? null),
    saveDraft: vi.fn(async (record: PurchaseOrderDraftRecord) => {
      records.set(record.shopId, record);
    }),
    clearDraft: vi.fn(async (shopId: string) => {
      records.delete(shopId);
    }),
  };

  beforeEach(() => {
    localizedError.set(undefined);
    selectedOrder.set(null);
    suppliers.set([]);
    records.clear();
    canManagePurchaseOrders.set(true);
    facade.loadDetail.mockReset();
    facade.updateDraft.mockReset();
    facade.createDraft.mockReset();
    facade.placeOrder.mockReset();
    facade.clearDetail.mockReset();
    suppliersFacade.load.mockReset();
    storage.loadDraft.mockClear();
    storage.saveDraft.mockClear();
    storage.clearDraft.mockClear();

    TestBed.configureTestingModule({
      imports: [
        PurchaseOrderBuilderPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        provideRouter([
          { path: 'inventory/purchase-orders', redirectTo: '' },
          { path: 'inventory/purchase-orders/:purchaseOrderId', redirectTo: '' },
        ]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: { get: (key: string) => (key === 'purchaseOrderId' ? 'po-1' : null) },
            },
          },
        },
        { provide: AuthService, useValue: { session } },
        { provide: ShopPermissionsService, useValue: { canManagePurchaseOrders } },
        { provide: PurchaseOrdersFacade, useValue: facade },
        { provide: SuppliersFacade, useValue: suppliersFacade },
        { provide: SupplierService, useValue: supplierService },
        { provide: PurchaseOrderDraftIndexedDbService, useValue: storage },
        {
          provide: ProductCatalogSyncService,
          useValue: { filterByName: () => [], findByName: () => null, upsertEntry: vi.fn() },
        },
        {
          provide: InventoryService,
          useValue: { generateItemBarcode: () => of({ barcode: 'BAR-1' }), addItem: vi.fn() },
        },
      ],
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('renders recognized builder field errors on native supplier and reference inputs', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    localizedError.set({
      messageKey: 'apiErrors.validationFailed',
      params: {},
      fieldErrors: ['supplierName', 'supplierReferenceNumber', 'expectedDeliveryDate'].map(
        (field) => ({ field, messageKey: 'apiErrors.invalidField', params: {} }),
      ),
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    for (const [field, selector] of [
      ['supplierName', 'input[formcontrolname="supplierName"]'],
      ['supplierReferenceNumber', 'input[formcontrolname="supplierReferenceNumber"]'],
      ['expectedDeliveryDate', 'input[formcontrolname="expectedDeliveryDate"]'],
    ]) {
      const input = document.querySelector(selector) as HTMLInputElement;
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(input.getAttribute('aria-describedby')).toBe('po-builder-' + field + '-error');
      const description = document.querySelector('#po-builder-' + field + '-error');
      expect(description?.textContent).toContain('apiErrors.invalidField');
    }
  });

  it('preserves supplier id when detail loads before supplier suggestions and another header field is autosaved', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    const component = fixture.componentInstance;
    component.purchaseOrderId = 'po-1';
    await component.ngOnInit();

    (
      component as unknown as {
        draftState: { replaceFromServer: (order: PurchaseOrderDetail) => void };
      }
    ).draftState.replaceFromServer(makeDetail());

    const supplier = (
      component as unknown as {
        resolveSupplier: (name: string) => { readonly id: string; readonly name: string } | null;
      }
    ).resolveSupplier('');
    await (
      component as unknown as {
        draftState: { updateHeader: (shopId: string, update: unknown) => Promise<void> };
      }
    ).draftState.updateHeader('shop-1', {
      supplier,
      notes: 'edited notes',
      purchaseOrderId: 'po-1',
    });

    component.saveDraft();

    expect(facade.updateDraft).toHaveBeenCalledWith(
      'po-1',
      expect.objectContaining({
        supplierId: 'supplier-1',
        notes: 'edited notes',
      }),
    );
  });

  it('blocks saving a draft with overlong header fields', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    const component = fixture.componentInstance;
    await component.ngOnInit();
    component.form.patchValue({
      supplierReferenceNumber: 'R'.repeat(101),
      notes: 'N'.repeat(1001),
    });

    component.saveDraft();

    expect(component.form.controls.supplierReferenceNumber.hasError('maxlength')).toBe(true);
    expect(component.form.controls.notes.hasError('maxlength')).toBe(true);
    expect(facade.createDraft).not.toHaveBeenCalled();
  });

  it('ignores a saved local draft from another purchase order on an edit route', async () => {
    records.set('shop-1', {
      shopId: 'shop-1',
      purchaseOrderId: 'po-2',
      supplier: null,
      orderDate: null,
      expectedDeliveryDate: null,
      supplierReferenceNumber: null,
      notes: 'wrong draft',
      lines: [{ itemId: 'item-2', description: 'Other', expectedQuantity: 1, unitCost: 5 }],
      updatedAt: '2026-06-01T00:00:00Z',
    });

    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    fixture.componentInstance.purchaseOrderId = 'po-1';
    await fixture.componentInstance.ngOnInit();

    const draftState = (
      fixture.componentInstance as unknown as {
        draftState: {
          header: () => { purchaseOrderId: string | null; notes: string | null };
          lines: () => readonly unknown[];
        };
      }
    ).draftState;

    expect(storage.clearDraft).toHaveBeenCalledWith('shop-1');
    expect(draftState.header().purchaseOrderId).toBeNull();
    expect(draftState.header().notes).toBeNull();
    expect(draftState.lines()).toEqual([]);
    expect(facade.loadDetail).toHaveBeenCalledWith('po-1');
  });

  it('hydrates an edit draft from the selected order only once', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    fixture.componentInstance.purchaseOrderId = 'po-1';
    await fixture.componentInstance.ngOnInit();

    const draftState = (
      fixture.componentInstance as unknown as {
        draftState: { replaceFromServer: (order: PurchaseOrderDetail) => void };
      }
    ).draftState;
    const replaceFromServerSpy = vi.spyOn(draftState, 'replaceFromServer');

    selectedOrder.set(makeDetail());
    fixture.detectChanges();

    expect(replaceFromServerSpy).toHaveBeenCalledTimes(1);
  });

  it.each([false, true])(
    'restores only an untouched supplier field while preserving typed notes (supplier edited: %s)',
    async (editSupplier) => {
      const pending = new Subject<{ supplierId: string; name: string; isActive: boolean; isSystem: boolean }>();
      supplierService.getSupplier.mockReturnValueOnce(pending);
      const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
      const component = fixture.componentInstance;
      component.purchaseOrderId = 'po-1';
      fixture.detectChanges();
      await fixture.whenStable();
      selectedOrder.set(makeDetail());
      fixture.detectChanges();
      await fixture.whenStable();
      vi.useFakeTimers();
      try {
        component.form.controls.notes.setValue('New typed notes');
        if (editSupplier) component.form.controls.supplierName.setValue('Changed supplier');
        pending.next({
          supplierId: 'supplier-1',
          name: 'Restored supplier',
          isActive: true,
          isSystem: false,
        });
        expect(component.form.controls.notes.value).toBe('New typed notes');
        expect(component.form.controls.supplierName.value).toBe(
          editSupplier ? 'Changed supplier' : 'Restored supplier',
        );
      } finally {
        fixture.destroy();
        vi.useRealTimers();
      }
    },
  );

  it('does not rehydrate repeatedly after resolving the supplier name', async () => {
    suppliers.set([
      { supplierId: 'supplier-1', name: 'Acme Traders', isActive: true, isSystem: false },
    ]);
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    fixture.componentInstance.purchaseOrderId = 'po-1';
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve));

    const draftState = (
      fixture.componentInstance as unknown as {
        draftState: {
          header: () => { supplier: { readonly id: string; readonly name: string } | null };
          replaceFromServer: (order: PurchaseOrderDetail) => void;
        };
      }
    ).draftState;
    const replaceFromServerSpy = vi.spyOn(draftState, 'replaceFromServer');

    selectedOrder.set(makeDetail());
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve));

    expect(replaceFromServerSpy).toHaveBeenCalledTimes(1);
    expect(draftState.header().supplier).toEqual({ id: 'supplier-1', name: 'Acme Traders' });
  });

  it('redirects to list when Staff tries to access builder', async () => {
    canManagePurchaseOrders.set(false);
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    await fixture.componentInstance.ngOnInit();

    expect(facade.loadDetail).not.toHaveBeenCalled();
    expect(storage.loadDraft).not.toHaveBeenCalled();
  });

  it('renders the builder with native form and table controls', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    await fixture.componentInstance.ngOnInit();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const host = document.body;
    expect(host.querySelector('input[role="combobox"][formcontrolname="supplierName"]')).toBeTruthy();
    expect(host.querySelectorAll('input[type="date"]').length).toBe(2);
    expect(host.querySelector('input[type="number"]')).toBeTruthy();
    expect(host.querySelector('table.ib-table')).toBeTruthy();
    expect(host.querySelector('textarea.ib-textarea')).toBeTruthy();
  });

  it('places an existing draft from the builder overlay', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    fixture.componentInstance.purchaseOrderId = 'po-1';
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const host = document.body;
    const placeButton = Array.from(host.querySelectorAll('button')).find((button) =>
      button.textContent?.includes('purchaseOrders.actions.placeOrder'),
    ) as HTMLButtonElement;

    expect(placeButton).toBeTruthy();
    placeButton.click();

    expect(facade.placeOrder).toHaveBeenCalledWith('po-1');
  });

  it('selects a duplicate-name supplier by ID and retains it after results change', async () => {
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    const component = fixture.componentInstance;
    await component.ngOnInit();
    vi.useFakeTimers();
    suppliers.set([
      { supplierId: 'first', name: 'Same', isActive: true, isSystem: false },
      { supplierId: 'late', name: 'Same', isActive: true, isSystem: false },
    ]);
    component['onSupplierSearch']({ query: 'Same' } as never);
    vi.advanceTimersByTime(250);
    const label = supplierOptionLabel(suppliers()[1] as unknown as Parameters<typeof supplierOptionLabel>[0]);
    component.form.controls.supplierName.setValue(label);
    const selected = component['resolveSupplier'](label);
    expect(selected?.id).toBe('late');
    await component['draftState'].updateHeader('shop-1', { supplier: selected });
    suppliers.set([]);
    component['onSupplierSearch']({ query: 'Other' } as never);
    vi.advanceTimersByTime(250);
    expect(component['resolveSupplier'](label)?.id).toBe('late');
    fixture.destroy();
    vi.useRealTimers();
  });

  it('updates supplier autocomplete suggestions from the query', async () => {
    suppliers.set([
      { supplierId: 'supplier-1', name: 'Acme Traders', isActive: true, isSystem: false },
      { supplierId: 'supplier-2', name: 'Beta Wholesale', isActive: true, isSystem: false },
      { supplierId: 'supplier-3', name: 'System Supplier', isActive: true, isSystem: true },
    ]);
    const fixture = TestBed.createComponent(PurchaseOrderBuilderPageComponent);
    await fixture.componentInstance.ngOnInit();

    vi.useFakeTimers();
    fixture.componentInstance['onSupplierSearch']({ query: 'ac' } as never);
    vi.advanceTimersByTime(250);

    const suggestions = (
      fixture.componentInstance as unknown as {
        supplierNameSuggestions: () => string[];
      }
    ).supplierNameSuggestions();
    expect(supplierService.getDirectory).toHaveBeenCalledWith(
      expect.objectContaining({
        search: 'ac',
        includeSystem: false,
        status: 'active',
        pageSize: 20,
      }),
    );
    expect(suggestions).toContain(supplierOptionLabel(suppliers()[0] as unknown as Parameters<typeof supplierOptionLabel>[0]));
    fixture.destroy();
    vi.useRealTimers();
  });
});

interface SupplierStub {
  readonly supplierId: string;
  readonly name: string;
  readonly isActive: boolean;
  readonly isSystem: boolean;
}

function makeDetail(): PurchaseOrderDetail {
  return {
    purchaseOrderId: 'po-1',
    purchaseOrderNumber: 'PO-2026-000001',
    status: 'Draft',
    supplierId: 'supplier-1',
    supplierName: 'Acme Traders',
    supplierReference: 'SUP-REF-001',
    receivedQuantity: 0,
    orderDate: null,
    expectedDeliveryDate: null,
    supplierReferenceNumber: null,
    notes: 'server notes',
    lines: [],
    expectedTotal: 0,
    createdAt: '2026-06-01T00:00:00Z',
    cancellationReason: null,
  };
}
