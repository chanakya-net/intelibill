import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { of } from 'rxjs';

import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { InventoryService } from '../../inventory/services/inventory.service';
import { ServiceService } from '../services/service.service';
import { EditServiceOverlayComponent } from './edit-service-overlay.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('EditServiceOverlayComponent', () => {
  const noGst = signal(false);
  const lookupProfile = signal<object | null>({});
  const serviceService = {
    updateService: vi.fn(() => of(void 0)),
  };

  const inventoryService = {
    lookupHsn: vi.fn(() =>
      of({
        suggestions: [{ hsnCode: '9983', gstRate: 18 }],
      }),
    ),
  };

  beforeEach(() => {
    noGst.set(false);
    lookupProfile.set({});
    serviceService.updateService.mockClear();
    inventoryService.lookupHsn.mockClear();
    TestBed.configureTestingModule({
      imports: [
        EditServiceOverlayComponent,
        ReactiveFormsModule,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        {
          provide: ShopGstCatalogueContextService,
          useValue: { noGst, salesHsnLookupContext: () => noGst() ? null : lookupProfile(),
            isRegularShop: signal(false), minHsnDigits: signal(4),
          },
        },
        { provide: ServiceService, useValue: serviceService },
        { provide: InventoryService, useValue: inventoryService },
      ],
    });
  });

  it('initializes the form with service values and read-only code', () => {
    const fixture = TestBed.createComponent(EditServiceOverlayComponent);
    const component = fixture.componentInstance;
    component.service = {
      serviceId: 'srv-1',
      code: 'SRV-0001',
      name: 'Installation',
      description: 'On-site install',
      price: 250,
      hsnCode: '9987',
      taxRatePercent: 18,
      taxIncluded: true,
      isActive: true,
    };
    component.ngOnInit();
    fixture.detectChanges();

    expect(component.form.value).toEqual({
      name: 'Installation',
      description: 'On-site install',
      price: 250,
      taxIncluded: true,
      supplyClass: 'Taxable',
      taxRatePercent: 18,
      hsnCode: '9987',
    });

    const codeInput = document.querySelector('[role="dialog"] input[readonly]') as HTMLInputElement;
    expect(codeInput.value).toBe('SRV-0001');
  });

  it('renders through the shared PrimeNG editor dialog controls', async () => {
    const fixture = TestBed.createComponent(EditServiceOverlayComponent);
    const component = fixture.componentInstance;
    component.service = {
      serviceId: 'srv-1',
      code: 'SRV-0001',
      name: 'Installation',
      description: 'On-site install',
      price: 250,
      hsnCode: '9987',
      taxRatePercent: 18,
      taxIncluded: true,
      isActive: true,
    };
    component.ngOnInit();
    fixture.detectChanges();

    component.form.controls.name.setValue('Support plan');
    component.onNameBlur();
    await new Promise<void>((resolve) => setTimeout(resolve));
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const dialog = document.querySelector('[role="dialog"]') as HTMLElement;

    expect(host.querySelector('ib-dialog')).toBeTruthy();
    expect(dialog.querySelector('.overlay')).toBeFalsy();
    expect(dialog.querySelectorAll('input[type="number"]')).toHaveLength(2);
    expect(dialog.querySelector('app-hsn-suggestion-popup')).toBeTruthy();
  });

  it('submits an update payload without changing the code', async () => {
    const fixture = TestBed.createComponent(EditServiceOverlayComponent);
    const component = fixture.componentInstance;
    component.service = {
      serviceId: 'srv-1',
      code: 'SRV-0001',
      name: 'Installation',
      description: null,
      price: 250,
      hsnCode: '9987',
      taxRatePercent: 18,
      taxIncluded: true,
      isActive: true,
    };
    component.ngOnInit();
    fixture.detectChanges();

    component.form.patchValue({
      name: 'Install & Setup',
      description: 'Updated',
      price: 300,
      taxIncluded: false,
      taxRatePercent: 12,
      hsnCode: '9983',
    });

    await component.onSubmit();

    expect(serviceService.updateService).toHaveBeenCalledWith('srv-1', {
      name: 'Install & Setup',
      description: 'Updated',
      price: 300,
      hsnCode: '9983',
      supplyClass: 'Taxable',
      taxRatePercent: 12,
      taxIncluded: false,
    });
  });

  it('renders validation feedback for every blocking edit field', () => {
    const fixture = TestBed.createComponent(EditServiceOverlayComponent);
    const component = fixture.componentInstance;
    component.service = {
      serviceId: 'srv-1',
      code: 'SRV-0001',
      name: 'Installation',
      description: null,
      price: 250,
      hsnCode: '9987',
      taxRatePercent: 18,
      taxIncluded: true,
      isActive: true,
    };
    fixture.detectChanges();
    component.form.patchValue({
      name: '',
      description: 'D'.repeat(1001),
      price: -1,
      taxRatePercent: 101,
      hsnCode: 'invalid',
    });
    component.form.markAllAsTouched();
    fixture.detectChanges();

    const host = document.querySelector('[role="dialog"]') as HTMLElement;

    expect(host.querySelectorAll('.field-error')).toHaveLength(5);
    expect(
      host.querySelector('input[formcontrolname="hsnCode"]')?.getAttribute('aria-describedby'),
    ).toBe('edit-service-hsn-error');
    expect(host.querySelector('input#edit-service-tax')?.getAttribute('aria-describedby')).toBe(
      'edit-service-tax-error',
    );
    expect(host.querySelector('input#edit-service-tax')?.getAttribute('aria-invalid')).toBe('true');
    expect(host.querySelector('input#edit-service-price')?.getAttribute('aria-describedby')).toBe(
      'edit-service-price-error',
    );
    expect(host.querySelector('input#edit-service-price')?.getAttribute('aria-invalid')).toBe(
      'true',
    );

    component.form.patchValue({ price: 300, taxRatePercent: 12 });
    fixture.detectChanges();

    expect(host.querySelector('input#edit-service-price')?.getAttribute('aria-invalid')).toBeNull();
    expect(host.querySelector('input#edit-service-tax')?.getAttribute('aria-invalid')).toBeNull();
  });

  it('matches the backend price and description constraints', () => {
    const fixture = TestBed.createComponent(EditServiceOverlayComponent);
    const component = fixture.componentInstance;

    component.form.patchValue({
      name: 'Installation',
      description: 'D'.repeat(1000),
      price: 0,
    });

    expect(component.form.controls.description.valid).toBe(true);
    expect(component.form.controls.price.hasError('min')).toBe(true);
  });
});
