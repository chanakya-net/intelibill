/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { knownExpiryPolicyProviders } from '../../../../tests/expiry/expiry-policy.providers';
import type { Signal } from '@angular/core';
import { signal } from '@angular/core';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { Store } from '@ngrx/store';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of, Subject, throwError } from 'rxjs';
import { vi } from 'vitest';

import { InventoryActions } from '../state/inventory.actions';
import {
  selectInventoryErrorMessage,
  selectInventoryLastMutationSucceeded,
  selectInventoryLastMutationType,
  selectInventorySubmitting,
} from '../state/inventory.selectors';
import { AddProductOverlayComponent } from './add-product-overlay.component';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { InventoryService } from '../services/inventory.service';
import type { HsnLookupResult } from '../services/inventory.models';
import { requiredValue } from '../../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AddProductOverlayComponent', () => {
  const noGst = signal(false);
  const lookupProfile = signal<object | null>({});
  const dispatch = vi.fn();
  const isSubmittingSignal = signal(false);
  const errorSignal = signal('');
  const lastMutationTypeSignal = signal<'add-item' | null>(null);
  const lastMutationSucceededSignal = signal(false);

  const store = {
    dispatch,
    selectSignal: vi.fn((selector: unknown): Signal<unknown> => {
      if (selector === selectInventorySubmitting) {
        return isSubmittingSignal;
      }

      if (selector === selectInventoryErrorMessage) {
        return errorSignal;
      }

      if (selector === selectInventoryLastMutationType) {
        return lastMutationTypeSignal;
      }

      if (selector === selectInventoryLastMutationSucceeded) {
        return lastMutationSucceededSignal;
      }

      return signal(undefined);
    }),
  };

  const productCatalogSync = {
    filterByName: vi.fn(() => []),
    filterByBarcode: vi.fn(() => []),
    findByName: vi.fn<(name: string) => { name: string; barcode: string } | undefined>(
      () => undefined,
    ),
    findByBarcode: vi.fn<(barcode: string) => { name: string; barcode: string } | undefined>(
      () => undefined,
    ),
  };

  const emptyLookupResult: HsnLookupResult = { suggestions: [] };
  const riceLookupResult: HsnLookupResult = {
    suggestions: [
      { hsnCode: '10063020', gstRate: 5 },
      { hsnCode: '10063020', gstRate: 0 },
      { hsnCode: '10063090', gstRate: 0.25 },
    ],
  };

  let fixture: ComponentFixture<AddProductOverlayComponent>;

  const suggestionListbox = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[role="listbox"][id^="hsn-suggestion-list-"]');

  /** Lets the lookup promise and the popup that follows it settle. */
  async function settleLookup(): Promise<void> {
    await new Promise<void>((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const hsnField = () => requiredValue(document.querySelector<HTMLInputElement>('#add-product-hsn'));

  async function focusHsn(): Promise<void> {
    hsnField().focus();
    await settleLookup();
  }

  async function pressInPopup(key: string): Promise<void> {
    hsnField().dispatchEvent(
      new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }),
    );
    await settleLookup();
  }

  const inventoryService = {
    lookupHsn: vi.fn(() => of(emptyLookupResult)),
    generateItemBarcode: vi.fn(() => of({ barcode: 'GEN-0001' })),
  };

  function setup(): AddProductOverlayComponent {
    TestBed.configureTestingModule({
      imports: [
        AddProductOverlayComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: ShopGstCatalogueContextService, useValue: {
          noGst, salesHsnLookupContext: () => noGst() ? null : lookupProfile(),
          isRegularShop: signal(false), minHsnDigits: signal(4),
        } },
        ...knownExpiryPolicyProviders(),
        { provide: Store, useValue: store },
        { provide: ProductCatalogSyncService, useValue: productCatalogSync },
        { provide: InventoryService, useValue: inventoryService },
      ],
    });

    fixture = TestBed.createComponent(AddProductOverlayComponent);
    fixture.detectChanges();
    return fixture.componentInstance;
  }

  beforeEach(() => {
    noGst.set(false);
    lookupProfile.set({});
    dispatch.mockReset();
    store.selectSignal.mockClear();
    productCatalogSync.filterByName.mockClear();
    productCatalogSync.filterByBarcode.mockClear();
    productCatalogSync.findByName.mockClear();
    productCatalogSync.findByBarcode.mockClear();
    inventoryService.lookupHsn.mockReset();
    inventoryService.lookupHsn.mockReturnValue(of(emptyLookupResult));
    inventoryService.generateItemBarcode.mockReset();
    inventoryService.generateItemBarcode.mockReturnValue(of({ barcode: 'GEN-0001' }));
    isSubmittingSignal.set(false);
    errorSignal.set('');
    lastMutationTypeSignal.set(null);
    lastMutationSucceededSignal.set(false);
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('explains expiry inheritance inside the product form without exposing shop administration', () => {
    setup();
    const dialog = requiredValue(document.querySelector('.cdk-overlay-pane.add-product-dialog'));
    expect(dialog).toBeTruthy();
    expect(dialog.querySelector('.product-form')?.textContent).toContain('expiry.newItemInherits');
    expect(dialog.querySelector('app-expiry-policy-form')).toBeNull();
  });

  it('does not submit when required fields are missing', () => {
    const component = setup();

    component.form.controls.name.setValue('');
    component.form.controls.barcode.setValue('');
    component.form.controls.uom.setValue('');

    component.onSubmit();

    expect(component.form.touched).toBe(true);
    expect(dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: InventoryActions.addItemRequested.type }),
    );
  });

  it('rejects whitespace-only required text', () => {
    const component = setup();

    component.form.patchValue({ name: '   ', barcode: '   ', uom: '   ' });

    expect(component.form.controls.name.hasError('required')).toBe(true);
    expect(component.form.controls.barcode.hasError('required')).toBe(true);
    expect(component.form.controls.uom.hasError('required')).toBe(true);
  });

  it('accepts item text at the backend length limits', () => {
    const component = setup();

    component.form.patchValue({
      name: 'N'.repeat(180),
      barcode: 'B'.repeat(128),
      description: 'D'.repeat(1000),
      uom: 'U'.repeat(32),
    });

    expect(component.form.valid).toBe(true);
  });

  it('dispatches add action with trimmed payload values', () => {
    const component = setup();

    component.form.controls.name.setValue('  Premium Tea  ');
    component.form.controls.barcode.setValue('  B001  ');
    component.form.controls.description.setValue('  Product description  ');
    component.form.controls.uom.setValue('  packet  ');
    component.form.controls.hsnCode.setValue('  0902  ');
    component.form.controls.defaultTaxRatePercent.setValue(5);
    component.form.controls.isActive.setValue(true);

    component.onSubmit();

    expect(dispatch).toHaveBeenCalledWith(InventoryActions.clearError());
    expect(dispatch).toHaveBeenCalledWith(InventoryActions.clearMutationStatus());
    expect(dispatch).toHaveBeenCalledWith(
      InventoryActions.addItemRequested({
        payload: {
          name: 'Premium Tea',
          barcode: 'B001',
          description: 'Product description',
          uom: 'packet',
          quantityScale: null,
          hsnCode: '0902',
          supplyClass: 'Taxable',
          defaultTaxRatePercent: 5,
          isActive: true,
        },
      }),
    );
  });

  function fillValid(component: AddProductOverlayComponent, uom: string): void {
    component.form.controls.name.setValue('Rice');
    component.form.controls.barcode.setValue('B001');
    component.form.controls.uom.setValue(uom);
  }

  function lastAddPayload(): { uom: string; quantityScale?: number | null } {
    const call = dispatch.mock.calls
      .map(
        (c) => c[0] as { type: string; payload?: { uom: string; quantityScale?: number | null } },
      )
      .filter((a) => a.type === InventoryActions.addItemRequested.type)
      .pop();
    return requiredValue(requiredValue(call).payload);
  }

  it('sends quantityScale null for a catalog unit and disables the precision select', () => {
    const component = setup();
    fillValid(component, 'kg');

    expect(component.form.controls.quantityScale.disabled).toBe(true);
    expect(component.form.controls.quantityScale.value).toBe(3);

    component.onSubmit();

    expect(lastAddPayload().quantityScale).toBeNull();
  });

  it('sends the chosen precision for a custom unit', () => {
    const component = setup();
    fillValid(component, 'Bundle');
    component.form.controls.quantityScale.setValue(2);

    expect(component.form.controls.quantityScale.enabled).toBe(true);

    component.onSubmit();

    expect(lastAddPayload()).toMatchObject({ uom: 'Bundle', quantityScale: 2 });
  });

  it('re-enables the precision select when a catalog label becomes custom', () => {
    const component = setup();
    fillValid(component, 'pcs');
    expect(component.form.controls.quantityScale.disabled).toBe(true);

    component.form.controls.uom.setValue('Bundle');

    expect(component.form.controls.quantityScale.enabled).toBe(true);
  });

  it('does not submit when HSN code or tax rate are invalid', () => {
    const component = setup();

    component.form.controls.name.setValue('Premium Tea');
    component.form.controls.barcode.setValue('B001');
    component.form.controls.uom.setValue('packet');
    component.form.controls.hsnCode.setValue('ABC');
    component.form.controls.defaultTaxRatePercent.setValue(101);

    component.onSubmit();

    expect(component.form.touched).toBe(true);
    expect(dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: InventoryActions.addItemRequested.type }),
    );
  });

  it('drops an in-flight suggestion when the next shop is unregistered', async () => {
    const response = new Subject<HsnLookupResult>();
    inventoryService.lookupHsn.mockReturnValueOnce(response);
    const component = setup();
    component.form.patchValue({ name: 'Premium Tea', barcode: 'T01', uom: 'PCS' });
    component.onNameBlur();
    expect(inventoryService.lookupHsn).toHaveBeenCalledTimes(1);

    lookupProfile.set(null);
    noGst.set(true);
    response.next({ suggestions: [{ hsnCode: '0902', gstRate: 18 }] });
    response.complete();
    await settleLookup();

    expect(document.querySelector('#add-product-hsn')).toBeNull();
    expect(component.form.controls.hsnCode.value).toBe('');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(0);
    component.onNameBlur();
    expect(inventoryService.lookupHsn).toHaveBeenCalledTimes(1);
  });

  it('looks up HSN and tax on name blur and autofills when there is a single match', async () => {
    const component = setup();
    const singleLookupResult: HsnLookupResult = {
      suggestions: [{ hsnCode: '0902', gstRate: 18 }],
    };
    inventoryService.lookupHsn.mockReturnValue(of(singleLookupResult));

    component.form.controls.name.setValue('Premium Tea');
    component.onNameBlur();

    await settleLookup();

    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Premium Tea');
    expect(component.form.controls.hsnCode.value).toBe('0902');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(18);
  });

  it('prefetches multiple matches on name blur and shows them when HSN receives focus', async () => {
    const component = setup();
    inventoryService.lookupHsn.mockReturnValue(of(riceLookupResult));

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();
    expect(suggestionListbox()).toBeNull();
    await focusHsn();

    expect(document.activeElement).toBe(hsnField());
    const rows = Array.from(requiredValue(suggestionListbox()).querySelectorAll('[role="option"]'));
    expect(rows.map((row) => row.getAttribute('data-hsn-code'))).toEqual([
      '10063020',
      '10063020',
      '10063090',
    ]);
    expect(rows.map((row) => row.getAttribute('data-gst-rate'))).toEqual(['5', '0', '0.25']);
    expect(rows[0].getAttribute('aria-selected')).toBe('true');
    expect(component.form.controls.hsnCode.value).toBe('');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(0);
  });

  it('fills HSN and GST rate from the row chosen with the arrow keys and Enter', async () => {
    const component = setup();
    inventoryService.lookupHsn.mockReturnValue(of(riceLookupResult));

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();
    await focusHsn();
    await pressInPopup('ArrowDown');
    await pressInPopup('ArrowDown');
    await pressInPopup('Enter');

    expect(component.form.controls.hsnCode.value).toBe('10063090');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(0.25);
    expect(suggestionListbox()).toBeNull();
    expect(dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: InventoryActions.addItemRequested.type }),
    );
  });

  it('fills HSN and GST rate from a row chosen with the mouse', async () => {
    const component = setup();
    inventoryService.lookupHsn.mockReturnValue(of(riceLookupResult));

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();
    await focusHsn();
    requiredValue(suggestionListbox()).querySelectorAll<HTMLElement>('[role="option"]')[1].click();
    await settleLookup();

    expect(component.form.controls.hsnCode.value).toBe('10063020');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(0);
    expect(suggestionListbox()).toBeNull();
  });

  it('changes nothing and keeps the dialog open when Escape closes the popup', async () => {
    const component = setup();
    const closed = vi.fn();
    component.closeRequested.subscribe(closed);
    inventoryService.lookupHsn.mockReturnValue(of(riceLookupResult));
    component.form.controls.hsnCode.setValue('1006');
    component.form.controls.defaultTaxRatePercent.setValue(12);

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();
    await focusHsn();
    await pressInPopup('Escape');

    expect(suggestionListbox()).toBeNull();
    expect(component.form.controls.hsnCode.value).toBe('1006');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(12);
    expect(closed).not.toHaveBeenCalled();
    expect(document.querySelector('.cdk-overlay-pane.add-product-dialog')).toBeTruthy();
  });

  it('does not reopen the popup when the unchanged name loses focus again', async () => {
    const component = setup();
    inventoryService.lookupHsn.mockReturnValue(of(riceLookupResult));

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();
    await focusHsn();
    await pressInPopup('Escape');
    component.onNameBlur();
    await settleLookup();

    expect(suggestionListbox()).toBeNull();
    expect(inventoryService.lookupHsn).toHaveBeenCalledTimes(1);
  });

  it('shows only the new name’s matches when HSN already has focus', async () => {
    const component = setup();
    const response = new Subject<HsnLookupResult>();
    inventoryService.lookupHsn.mockReturnValueOnce(of(riceLookupResult)).mockReturnValueOnce(response);
    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();

    component.form.controls.name.setValue('Green tea');
    component.onNameBlur();
    await focusHsn();
    expect(suggestionListbox()).toBeNull();

    response.next({ suggestions: [{ hsnCode: '0902', gstRate: 0 }, { hsnCode: '0902', gstRate: 5 }] });
    await settleLookup();
    const rows = requiredValue(suggestionListbox()).querySelectorAll('[role="option"]');
    expect(Array.from(rows, (row) => row.getAttribute('data-hsn-code'))).toEqual(['0902', '0902']);
    expect(document.activeElement).toBe(hsnField());
  });

  it('keeps a late response hidden after focus moves from HSN to tax', async () => {
    const component = setup();
    const response = new Subject<HsnLookupResult>();
    inventoryService.lookupHsn.mockReturnValue(response);
    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    hsnField().focus();
    const tax = requiredValue(document.querySelector<HTMLInputElement>('#add-product-tax'));
    tax.focus();

    response.next(riceLookupResult);
    await settleLookup();
    expect(suggestionListbox()).toBeNull();
    expect(document.activeElement).toBe(tax);

    hsnField().focus();
    await settleLookup();
    expect(suggestionListbox()).toBeTruthy();
    expect(inventoryService.lookupHsn).toHaveBeenCalledTimes(1);
  });

  it('leaves the fields unchanged and shows no popup when nothing is found', async () => {
    const component = setup();
    component.form.controls.hsnCode.setValue('1006');
    component.form.controls.defaultTaxRatePercent.setValue(12);

    component.form.controls.name.setValue('Unknown thing');
    component.onNameBlur();
    await settleLookup();

    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Unknown thing');
    expect(suggestionListbox()).toBeNull();
    expect(component.form.controls.hsnCode.value).toBe('1006');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(12);
  });

  it('leaves the fields unchanged when the lookup fails', async () => {
    const component = setup();
    inventoryService.lookupHsn.mockReturnValue(throwError(() => new Error('offline')));
    component.form.controls.hsnCode.setValue('1006');

    component.form.controls.name.setValue('Basmati rice');
    component.onNameBlur();
    await settleLookup();

    expect(suggestionListbox()).toBeNull();
    expect(component.form.controls.hsnCode.value).toBe('1006');
  });

  it('looks up HSN and tax when a product name is selected', async () => {
    const component = setup();
    const singleLookupResult: HsnLookupResult = {
      suggestions: [{ hsnCode: '2106', gstRate: 12 }],
    };
    inventoryService.lookupHsn.mockReturnValue(of(singleLookupResult));
    productCatalogSync.findByName.mockReturnValue({ name: 'Mix', barcode: 'BAR-12' });

    component.form.controls.name.setValue('Mix');
    component.onNameSelected('Mix');

    await settleLookup();

    expect(component.form.controls.barcode.value).toBe('BAR-12');
    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Mix');
    expect(component.form.controls.hsnCode.value).toBe('2106');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(12);
  });

  it('looks up HSN and tax when barcode selection resolves to catalog item name', async () => {
    const component = setup();
    const singleLookupResult: HsnLookupResult = {
      suggestions: [{ hsnCode: '3004', gstRate: 5 }],
    };
    inventoryService.lookupHsn.mockReturnValue(of(singleLookupResult));
    productCatalogSync.findByBarcode.mockReturnValue({ name: 'Syrup', barcode: 'B-5' });

    component.onBarcodeSelected('B-5');

    await settleLookup();

    expect(component.form.controls.name.value).toBe('Syrup');
    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Syrup');
    expect(component.form.controls.hsnCode.value).toBe('3004');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(5);
  });

  it('generates barcode and patches form when barcode field is empty', async () => {
    const component = setup();
    component.form.controls.barcode.setValue('');

    await component.onGenerateBarcode();

    expect(inventoryService.generateItemBarcode).toHaveBeenCalled();
    expect(component.form.controls.barcode.value).toBe('GEN-0001');
    expect(component.barcodeReplaceConfirmVisible()).toBe(false);
    expect(component.barcodeGenerateError()).toBe('');
  });

  it('shows replace confirmation when barcode field has value', async () => {
    const component = setup();
    component.form.controls.barcode.setValue('EXISTING-BAR');

    await component.onGenerateBarcode();

    expect(inventoryService.generateItemBarcode).toHaveBeenCalled();
    expect(component.barcodeReplaceConfirmVisible()).toBe(true);
    expect(component.form.controls.barcode.value).toBe('EXISTING-BAR');
  });

  it('patches barcode on confirmation', async () => {
    const component = setup();
    component.form.controls.barcode.setValue('EXISTING-BAR');

    await component.onGenerateBarcode();
    component.confirmBarcodeReplace();

    expect(component.form.controls.barcode.value).toBe('GEN-0001');
    expect(component.barcodeReplaceConfirmVisible()).toBe(false);
  });

  it('keeps existing barcode on cancellation', async () => {
    const component = setup();
    component.form.controls.barcode.setValue('EXISTING-BAR');

    await component.onGenerateBarcode();
    component.cancelBarcodeReplace();

    expect(component.form.controls.barcode.value).toBe('EXISTING-BAR');
    expect(component.barcodeReplaceConfirmVisible()).toBe(false);
  });

  it('sets error signal when generate barcode fails', async () => {
    inventoryService.generateItemBarcode.mockReturnValue(throwError(() => new Error('network')));
    const component = setup();
    component.form.controls.barcode.setValue('');

    await component.onGenerateBarcode();

    expect(component.barcodeGenerateError()).toBe('inventory.generateBarcodeError');
    expect(component.form.controls.barcode.value).toBe('');
  });

  it('does not submit generate while already generating', async () => {
    let resolve!: (v: { barcode: string }) => void;
    inventoryService.generateItemBarcode.mockReturnValue(
      new (await import('rxjs')).Observable((sub) => {
        resolve = (v) => {
          sub.next(v);
          sub.complete();
        };
      }),
    );
    const component = setup();

    const p1 = component.onGenerateBarcode();
    const p2 = component.onGenerateBarcode();
    resolve({ barcode: 'GEN-X' });
    await Promise.all([p1, p2]);

    expect(inventoryService.generateItemBarcode).toHaveBeenCalledTimes(1);
  });

  it('does not call lookup for short product names', async () => {
    const component = setup();

    component.form.controls.name.setValue('AB');
    component.onNameBlur();

    await settleLookup();

    expect(inventoryService.lookupHsn).not.toHaveBeenCalled();
  });

  it('does not override manually edited HSN and tax values', async () => {
    const component = setup();
    const singleLookupResult: HsnLookupResult = {
      suggestions: [{ hsnCode: '0902', gstRate: 18 }],
    };
    inventoryService.lookupHsn.mockReturnValue(of(singleLookupResult));

    component.form.controls.name.setValue('Premium Tea');
    component.form.controls.hsnCode.setValue('9999');
    component.form.controls.hsnCode.markAsDirty();
    component.form.controls.defaultTaxRatePercent.setValue(2);
    component.form.controls.defaultTaxRatePercent.markAsDirty();

    component.onNameBlur();

    await settleLookup();

    expect(inventoryService.lookupHsn).toHaveBeenCalledWith('Premium Tea');
    expect(component.form.controls.hsnCode.value).toBe('9999');
    expect(component.form.controls.defaultTaxRatePercent.value).toBe(2);
  });
});
