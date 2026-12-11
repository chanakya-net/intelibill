import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { NewSalePageComponent } from '../../../app/features/sales/pages/new-sale-page.component';
import { setupNewSalePageTestBed } from './test-helpers';
import { requiredValue } from '../../../../tests/helpers/required-value';

describe('new-sale-page: confirmation dialog orchestration', () => {
  let deps: ReturnType<typeof setupNewSalePageTestBed>['deps'];

  beforeEach(() => {
    deps = setupNewSalePageTestBed().deps;
  });

  afterEach(() => {
    vi.restoreAllMocks();
    TestBed.resetTestingModule();
  });

  it('maps last recorded sale into confirmation result', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;

    deps.salesFacade.lastRecordedSale.set({
      saleId: 'sale-1',
      invoiceNumber: 'INV-1',
      totalAmount: 50,
    });

    const result = vm.saleConfirmationResult();
    expect(result).toEqual(
      expect.objectContaining({
        saleId: 'sale-1',
        invoiceNumber: 'INV-1',
        totalAmount: 50,
        isOffline: false,
      }),
    );
  });

  it('closes confirmation and navigates to sales when Done is clicked', async () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;

    deps.salesFacade.lastRecordedSale.set({
      saleId: 'sale-1',
      invoiceNumber: 'INV-1',
      totalAmount: 50,
    });
    vm.showConfirmation.set(true);
    fixture.detectChanges();
    await fixture.whenStable();

    const doneButton = document.querySelector<HTMLButtonElement>('button.sale-confirmation__done');
    expect(doneButton).toBeTruthy();

    requiredValue(doneButton).click();
    fixture.detectChanges();

    expect(vm.showConfirmation()).toBe(false);
    expect(deps.salesFacade.clearMutationStatus).toHaveBeenCalled();
    expect(deps.salesFacade.clearLastRecordedSale).toHaveBeenCalled();
    expect(deps.router.navigate).toHaveBeenCalledWith(['/sales']);
  });
});
