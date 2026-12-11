import { LocalizationService } from '../../../core/i18n/localization.service';
import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { setupNewSalePageTestBed } from '../../../../tests/sales/new-sale-page/test-helpers';
import { NewSalePageComponent } from './new-sale-page.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

beforeEach(() => {
  TestBed.configureTestingModule({
    providers: [{ provide: LocalizationService, useValue: { currentLanguage: () => 'en-IN' } }],
  });
});

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('checkout keyboard feedback', () => {
  afterEach(() => {
    vi.useRealTimers();
    TestBed.resetTestingModule();
  });

  it('invalid_payment_has_one_summary and explicit submission focuses its associated control', async () => {
    vi.useFakeTimers();
    const { deps } = setupNewSalePageTestBed();
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    const vm = component.vm;
    vm.searchInput.set('oreo');
    await vm.onBarcodeSearch();
    await vi.advanceTimersByTimeAsync(300);
    fixture.detectChanges();
    // A validator refusal is independent of the payment arithmetic subscriptions.
    vm.paymentForm.controls.paidAmount.setErrors({ min: true });
    vm.paymentSplitError.set('sales.newSale.invalidPaymentSplit');
    fixture.detectChanges();
    component.onPaymentSubmitRequested();
    fixture.detectChanges();
    await vi.advanceTimersByTimeAsync(0);
    fixture.detectChanges();
    const summary = fixture.nativeElement.querySelector(
      '[data-checkout-error-summary]',
    ) as HTMLElement;
    expect(summary).toBeTruthy();
    expect(fixture.nativeElement.querySelectorAll('[data-checkout-error-summary]')).toHaveLength(1);
    expect(summary.getAttribute('role')).toBe('alert');
    // Independent till-capability feedback can also be present. This failed payment
    // has exactly one live summary; its field description stays non-live.
    expect(
      Array.from(
        fixture.nativeElement.querySelectorAll('[role="alert"]') as NodeListOf<HTMLElement>,
      ).filter((node) => node.textContent?.includes('sales.newSale.invalidPaymentSplit')),
    ).toHaveLength(1);
    expect(document.activeElement).toBe(summary);
    const link = requiredValue(summary.querySelector<HTMLAnchorElement>('a'));
    expect(document.getElementById(link.hash.slice(1))?.getAttribute('aria-invalid')).toBe('true');
    expect(deps.salesFacade.recordSale).not.toHaveBeenCalled();
  });

  it('does not steal focus when background errors or retry feedback changes', () => {
    setupNewSalePageTestBed();
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const input = fixture.nativeElement.querySelector('input') as HTMLInputElement;
    input.focus();
    fixture.componentInstance.vm.paymentSplitError.set('sales.newSale.previewRequired');
    fixture.detectChanges();
    expect(document.activeElement).toBe(input);
  });

  it('renders checkout server errors inside the checkout summary directly above Record Sale', () => {
    const { deps } = setupNewSalePageTestBed();
    const fixture = TestBed.createComponent(NewSalePageComponent);
    deps.salesFacade.errorMessage.set('errors.invoice.hsnRequired');
    fixture.detectChanges();

    const summaryHost = fixture.nativeElement.querySelector('app-cart-checkout-summary') as HTMLElement;
    const serverError = summaryHost.querySelector('[data-checkout-server-error]') as HTMLElement | null;
    const recordBtn = summaryHost.querySelector('.record-sale-btn') as HTMLElement | null;

    expect(serverError).toBeTruthy();
    expect(serverError?.textContent).toContain('errors.invoice.hsnRequired');
    expect(recordBtn).toBeTruthy();
    expect(
      requiredValue(serverError).compareDocumentPosition(requiredValue(recordBtn)) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it('lists offending cart lines, caps at five, highlights rows, and scrolls on click', async () => {
    vi.useFakeTimers();
    const { deps } = setupNewSalePageTestBed();
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;
    vm.searchInput.set('oreo');
    await vm.onBarcodeSearch();
    await vi.advanceTimersByTimeAsync(300);
    fixture.detectChanges();

    const firstLine = vm.cart()[0];
    deps.salesFacade.errorMessage.set('errors.invoice.hsnRequired');
    deps.salesFacade.localizedError?.set({
      messageKey: 'errors.invoice.hsnRequired',
      params: {},
      fieldErrors: [],
      affectedItems: [
        { lineNumber: 1, itemName: firstLine.itemName, barcode: firstLine.barcode },
        { lineNumber: 2, itemName: 'Item 2', barcode: 'BC-2' },
        { lineNumber: 3, itemName: 'Item 3', barcode: 'BC-3' },
        { lineNumber: 4, itemName: 'Item 4', barcode: 'BC-4' },
        { lineNumber: 5, itemName: 'Item 5', barcode: 'BC-5' },
        { lineNumber: 6, itemName: 'Item 6', barcode: 'BC-6' },
      ],
    });
    fixture.detectChanges();

    const itemLinks = fixture.nativeElement.querySelectorAll(
      '[data-checkout-error-items] .checkout-error-item-link',
    ) as NodeListOf<HTMLButtonElement>;
    expect(itemLinks).toHaveLength(5);
    expect(fixture.nativeElement.querySelector('.checkout-error-items-more')?.textContent).toContain(
      'sales.newSale.affectedItemsMore',
    );

    const offendingRow = fixture.nativeElement.querySelector(
      `tr[data-cart-line-key="${firstLine.clientLineKey}"]`,
    ) as HTMLTableRowElement;
    expect(offendingRow.classList.contains('cart-row--error')).toBe(true);

    const scrollSpy = vi.fn();
    offendingRow.scrollIntoView = scrollSpy;
    itemLinks[0].click();
    expect(scrollSpy).toHaveBeenCalledWith({ behavior: 'smooth', block: 'center' });
    expect(vm.highlightedRowKeys().has(firstLine.clientLineKey)).toBe(true);
  });
});
