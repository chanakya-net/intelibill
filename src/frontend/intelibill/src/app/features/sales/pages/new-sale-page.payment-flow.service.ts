import { computed, signal } from '@angular/core';
import type { ShopScope } from '../../../core/context/shop-scope';
import { operatingAccessErrorKey } from '../../billing/status/operating-access-hint.service';
import { NewSalePageDiscountValidationService } from './new-sale-page.discount-validation.service';
import type {
  CreditNoteRedemptionRequest,
  SalePreviewDto,
  SalePreviewLineDto,
} from '../services/sale.models';

export abstract class NewSalePagePaymentFlowService extends NewSalePageDiscountValidationService {
  private readonly lookupRefusal = signal<{ scope: ShopScope | null; lineKey: string; key: string } | null>(null);
  private readonly productLookupRequests = new Map<string, symbol>();
  readonly productLookupError = computed(() => {
    const refusal = this.lookupRefusal();
    return refusal?.scope === this.partyContext.scope() &&
      this.cart().some((item) => item.clientLineKey === refusal.lineKey)
      ? refusal.key : null;
  });

  syncPaymentSplitFromPaid(rawPaid: number | null, total = this.totalAmount()): void {
    const paidControl = this.paymentForm.controls.paidAmount;
    const dueControl = this.paymentForm.controls.dueAmount;
    const payableTotal = this.getPayableAmount(total);
    const normalizedPaid = this.normalizeAmount(rawPaid, payableTotal);
    const normalizedDue = this.roundAmount(payableTotal - normalizedPaid);

    this.isSyncingPaymentControls = true;
    try {
      if (!this.areAmountsEqual(Number(paidControl.value ?? 0), normalizedPaid)) {
        paidControl.setValue(normalizedPaid, { emitEvent: false });
      }
      this.paidAmountValue.set(paidControl.value);

      if (!this.areAmountsEqual(Number(dueControl.value ?? 0), normalizedDue)) {
        dueControl.setValue(normalizedDue, { emitEvent: false });
      }
      this.dueAmountValue.set(dueControl.value);
    } finally {
      this.isSyncingPaymentControls = false;
    }
  }

  syncPaymentSplitFromDue(rawDue: number | null, total = this.totalAmount()): void {
    const paidControl = this.paymentForm.controls.paidAmount;
    const dueControl = this.paymentForm.controls.dueAmount;
    const payableTotal = this.getPayableAmount(total);
    const normalizedDue = this.normalizeAmount(rawDue, payableTotal);
    const normalizedPaid = this.roundAmount(payableTotal - normalizedDue);

    this.isSyncingPaymentControls = true;
    try {
      if (!this.areAmountsEqual(Number(dueControl.value ?? 0), normalizedDue)) {
        dueControl.setValue(normalizedDue, { emitEvent: false });
      }
      this.dueAmountValue.set(dueControl.value);

      if (!this.areAmountsEqual(Number(paidControl.value ?? 0), normalizedPaid)) {
        paidControl.setValue(normalizedPaid, { emitEvent: false });
      }
      this.paidAmountValue.set(paidControl.value);
    } finally {
      this.isSyncingPaymentControls = false;
    }
  }

  protected override getPayableAmount(total = this.totalAmount()): number {
    return this.roundAmount(Math.max(0, total - this.getCreditNoteAppliedAmount()));
  }

  protected override getCreditNoteAppliedAmount(): number {
    return 0;
  }

  protected override getCreditNoteRedemptions(): readonly CreditNoteRedemptionRequest[] {
    return [];
  }

  normalizeAmount(value: number | null | undefined, total: number): number {
    return this.roundAmount(Math.max(0, Math.min(Number(value ?? 0), total)));
  }

  toFiniteAmount(value: number | null | undefined): number {
    const amount = Number(value ?? 0);
    return Number.isFinite(amount) ? this.roundAmount(amount) : Number.NaN;
  }

  roundAmount(value: number): number {
    return Number(value.toFixed(2));
  }

  areAmountsEqual(left: number, right: number): boolean {
    return this.roundAmount(left) === this.roundAmount(right);
  }

  enforceNoCustomerCreditRestrictions(): void {
    const dueControl = this.paymentForm.controls.dueAmount;

    if (this.paymentForm.controls.paymentMethod.value === 4) {
      this.paymentMethodValue.set(1);
      this.paymentForm.controls.paymentMethod.setValue(1);
    }

    if (Number(this.paymentForm.getRawValue().dueAmount ?? 0) !== 0) {
      this.lastEditedPaymentField.set('due');
      this.syncPaymentSplitFromDue(0);
    }

    if (dueControl.enabled) {
      dueControl.disable({ emitEvent: false });
    }
  }

  resetSearchAndPickerState(): void {
    this.showBatchPicker.set(false);
    this.selectedSellable.set(null);
    this.onBatchSearchTermChanged('');
    this.batchPickerForm.reset({ batchNumber: '', quantity: 1 });
    // The next pick starts from one unit, not a part quantity typed for another item.
    this.batchPickerQuantity.set(1);
    this.availableBatches.set([]);
    this.availableSellables.set([]);
    this.batchSearchError.set('');
  }

  applyProductDefaultsForLine(clientLineKey: string, itemName: string, barcode: string): void {
    const normalizedName = itemName?.trim();
    const normalizedBarcode = barcode?.trim();
    if (!normalizedName && !normalizedBarcode) {
      return;
    }

    const scope = this.partyContext.scope();
    const request = Symbol();
    this.productLookupRequests.set(clientLineKey, request);
    if (this.lookupRefusal()?.lineKey === clientLineKey) this.lookupRefusal.set(null);

    const isCurrent = () => {
      if (this.productLookupRequests.get(clientLineKey) !== request) return false;
      this.productLookupRequests.delete(clientLineKey);
      return scope === this.partyContext.scope();
    };

    this.inventoryService
      .getProductDetailsByNameOrBarcode(normalizedName, normalizedBarcode)
      .subscribe({
        next: (details) => {
          if (!isCurrent()) return;
          const resolvedHsn = this.normalizeHsnCode(details.hsnCode);
          if (resolvedHsn) this.cartState.applyResolvedHsnCodeIfMissing(clientLineKey, resolvedHsn);
        },
        error: (error: unknown) => {
          if (!isCurrent()) return;
          const key = operatingAccessErrorKey(error);
          if (key) this.lookupRefusal.set({ scope, lineKey: clientLineKey, key });
        },
      });
  }

  getEventNotificationKey(eventType: string): string {
    const keyMap: Record<string, string> = {
      PricingChanged: 'pricingUpdated',
      ItemApplicabilityChanged: 'itemUpdated',
      DiscountRuleChanged: 'discountUpdated',
      InventoryBatchVoided: 'inventoryUpdated',
    };
    return keyMap[eventType] ?? 'updated';
  }

  detectAndHighlightChangedRows(
    oldPreview: SalePreviewDto | null,
    newPreview: SalePreviewDto,
  ): void {
    const highlightedKeys = new Set<string>();

    if (!oldPreview) {
      // If no previous preview, highlight all rows
      newPreview.lines.forEach((line) => {
        if (line.clientLineKey) {
          highlightedKeys.add(line.clientLineKey);
        }
      });
    } else {
      // Compare each line with old preview and detect changes
      const oldLinesByKey = new Map<string, SalePreviewLineDto>();
      oldPreview.lines.forEach((line) => {
        if (line.clientLineKey) {
          oldLinesByKey.set(line.clientLineKey, line);
        }
      });

      newPreview.lines.forEach((newLine) => {
        if (!newLine.clientLineKey) return;

        const oldLine = oldLinesByKey.get(newLine.clientLineKey);
        if (!oldLine) {
          highlightedKeys.add(newLine.clientLineKey);
          return;
        }

        // Check if pricing or discount changed
        if (
          newLine.lineTotalAmount !== oldLine.lineTotalAmount ||
          newLine.itemDiscountAmount !== oldLine.itemDiscountAmount ||
          newLine.saleDiscountAmount !== oldLine.saleDiscountAmount ||
          newLine.salesPrice !== oldLine.salesPrice ||
          newLine.taxAmount !== oldLine.taxAmount
        ) {
          highlightedKeys.add(newLine.clientLineKey);
        }
      });
    }

    this.highlightedRowKeys.set(highlightedKeys);

    // Auto-clear highlights after 1.5 seconds (fade transition)
    setTimeout(() => {
      this.highlightedRowKeys.set(new Set());
    }, 1500);
  }

  resetTransientState(): void {
    this.cancelBarcodeSearches();
    this.cartState.onClearCart();
    this.isSaleDiscountEditorOpen.set(false);
    this.saleDiscountType.set(0);
    this.saleDiscountValue.set(0);
    this.saleDiscountError.set('');
    this.onBatchSearchTermChanged('');
    this.customerNameSuggestions.set([]);
    this.customerForm.reset();
    this.selectedCustomerId.set(null);
    this.selectedCustomerName.set(null);
    this.paymentForm.reset({ paymentMethod: 1, paidAmount: 0, dueAmount: 0 });
    this.paymentMethodValue.set(1);
    this.paidAmountValue.set(0);
    this.dueAmountValue.set(0);
    this.paymentSplitError.set('');
    this.offlinePermitEndedAt.set('');
    this.salePreview.clearPreviewState();
  }

  onDone(): void {
    this.showConfirmation.set(false);
    this.salesFacade.clearMutationStatus();
    this.salesFacade.clearLastRecordedSale();
    void Promise.resolve(this.router.navigate(['/sales'])).then((navigated) => {
      if (!navigated) return;
      const heading = document.querySelector<HTMLElement>('main h1');
      if (heading) {
        heading.tabIndex = -1;
        heading.focus();
      }
    });
  }

  onOfflineDone(): void {
    this.showOfflineConfirmation.set(false);
    this.offlineConfirmation.set(null);
    this.blockedOfflinePrintUrl.set(null);
    void Promise.resolve(this.router.navigate(['/sales'])).then((navigated) => {
      if (!navigated) return;
      const heading = document.querySelector<HTMLElement>('main h1');
      if (heading) {
        heading.tabIndex = -1;
        heading.focus();
      }
    });
  }
}
