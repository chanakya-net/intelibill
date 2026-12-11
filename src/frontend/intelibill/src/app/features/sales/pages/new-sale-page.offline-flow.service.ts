import { NewSalePagePaymentFlowService } from './new-sale-page.payment-flow.service';
import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import { OfflineSalePreviewError } from '../services/offline-sale-state.service';
import { offlineSaleSelections } from '../services/offline-sale-catalog';
import { batchToGoodsSellable } from '../utils/sellable-goods.mapper';
import type { CartItem } from '../services/sale-cart-state.service';
import { openDetachedPrintWindow, openPrintWindow } from '../utils/print-window';

export abstract class NewSalePageOfflineFlowService extends NewSalePagePaymentFlowService {
  async searchOfflineCatalog(term: string): Promise<void> {
    this.isSearchingBatches.set(true);
    this.batchSearchError.set('');
    this.availableBatches.set([]);
    this.availableSellables.set([]);
    this.showBatchPicker.set(false);

    try {
      const batches = await this.offlineSaleState.searchOfflineCatalog(term);
      if (batches.length === 0) {
        this.batchSearchError.set('sales.newSale.noBatchesFound');
        return;
      }

      this.availableBatches.set(batches.filter(batch => batch.lineType !== 'service'));
      this.availableSellables.set(batches.map(batch => batch.lineType === 'service' && batch.serviceId ? {
        kind: 'Service',
        serviceId: batch.serviceId,
        code: batch.barcode,
        name: batch.itemName,
        description: null,
        price: batch.salesPrice,
        hsnCode: batch.hsnCode ?? null,
        taxRatePercent: batch.taxRatePercent,
        taxIncluded: batch.taxIncluded,
      } : batchToGoodsSellable(batch)));
      this.showBatchPicker.set(true);
    } catch (error) {
      this.batchSearchError.set(
        error instanceof Error && error.message === 'expiry.offline.refresh'
          ? error.message
          : 'sales.newSale.searchError',
      );
    } finally {
      this.isSearchingBatches.set(false);
    }
  }

  async refreshOfflinePreview(cart: readonly CartItem[]): Promise<void> {
    const shopId = this.activeShopId();
    if (!shopId) {
      this.salePreview.clearPreviewState();
      return;
    }

    if (!this.checkoutPreview()?.offlineGstMode) this.salePreview.clearPreviewState();
    const requestId = this.salePreview.beginPreviewRequest();

    try {
      const preview = await this.offlineSaleState.buildOfflinePreview(cart, {
        paymentMethod: this.paymentForm.controls.paymentMethod.value,
        paidAmount: this.toFiniteAmount(this.paymentForm.controls.paidAmount.value),
        customerId: this.selectedCustomerId(),
        customerName: this.customerForm.controls.customerName.value.trim() || null,
        customerPhone: this.customerForm.controls.customerPhone.value.trim() || null,
        saleDiscountType: this.saleDiscountType(),
        saleDiscountValue: this.saleDiscountValue(),
      }, this.serviceCart());
      this.salePreview.finishPreviewRequest(requestId, preview, {
        onPreviewApplied: (nextPreview, oldPreview) => {
          this.revalidateLineOverrides(this.cart());
          this.detectAndHighlightChangedRows(oldPreview, nextPreview);
          this.revalidateDiscountsAgainstPreview();
        },
      });
    } catch (error) {
      this.salePreview.finishPreviewRequest(requestId, null, {
        failed: true,
        errorMessage: error instanceof OfflineSalePreviewError ? error.message : 'sales.newSale.previewError',
      });
    }
  }

  // eslint-disable-next-line complexity -- Retain offline submission guards and their order of refusal.
  async onOfflineSubmit(): Promise<void> {
    if (this.isOfflineSubmitting()) return;

    const epoch = this.partyContext.epoch();
    const scope = this.checkoutScope();
    const shopScope = this.partyContext.scope();
    const sessionId = this.authService.session()?.sessionId;
    const isCurrent = () => this.partyContext.scope() === shopScope && this.partyContext.epoch() === epoch &&
      this.checkoutScope().shopId === scope.shopId && this.checkoutScope().userId === scope.userId &&
      this.authService.session()?.sessionId === sessionId;
    this.offlineSubmission.set(isCurrent);
    this.paymentSplitError.set('');
    this.offlinePermitEndedAt.set('');

    try {
      if (!await this.cartState.persistCart()) {
        if (isCurrent()) this.paymentSplitError.set('sales.newSale.draftSaveFailed');
        return;
      }
      if (!isCurrent()) return;
      const clientSaleId = await this.salesCartStorage.reserveOfflineCheckoutId(scope, this.checkoutCartLineIds());
      if (!isCurrent()) return;
      if (!clientSaleId) {
        this.paymentSplitError.set('sales.newSale.draftSaveFailed');
        return;
      }
      const result = await this.offlineSaleState.submitOfflineSale({
        clientSaleId,
        paymentMethod: this.paymentForm.controls.paymentMethod.value,
        paidAmount: this.toFiniteAmount(this.paymentForm.controls.paidAmount.value),
        dueAmount: this.toFiniteAmount(this.paymentForm.controls.dueAmount.value),
        totalAmount: this.roundAmount(this.totalAmount()),
        customerId: this.selectedCustomerId(),
        customerName: this.customerForm.controls.customerName.value.trim() || null,
        customerPhone: this.customerForm.controls.customerPhone.value.trim() || null,
        selectedCustomerId: this.selectedCustomerId(),
        saleDiscountType: this.saleDiscountType(),
        saleDiscountValue: this.saleDiscountValue(),
        lines: offlineSaleSelections(this.cart(), this.serviceCart()),
      });

      if (!isCurrent()) return;
      if (result.ok) {
        this.showIssuedOfflineCheckout(result.confirmation);
        await this.cartState.persistCart();
        await this.offlineSaleState.refreshSnapshot();
      } else {
        this.paymentSplitError.set(result.errorKey);
        this.offlinePermitEndedAt.set(
          result.reconnectBy ? this.injector.get(LocaleFormattingService).formatExactInstant(result.reconnectBy) : '',
        );
      }
    } catch {
      if (isCurrent()) this.paymentSplitError.set('sales.newSale.offline.blockInvoiceUnavailable');
    } finally {
      if (this.offlineSubmission() === isCurrent) this.offlineSubmission.set(null);
    }
  }

  printA4(saleId: string): void {
    openDetachedPrintWindow(`/sales/${saleId}/print?template=a4`);
  }

  printThermal(saleId: string): void {
    openDetachedPrintWindow(`/sales/${saleId}/print?template=thermal`);
  }

  printOfflineA4(): void {
    const confirmation = this.offlineConfirmation();
    if (!confirmation) {
      return;
    }

    this.blockedOfflinePrintUrl.set(
      openPrintWindow(`/sales/${confirmation.clientSaleId}/print?template=a4&offline=1`),
    );
  }

  printOfflineThermal(): void {
    const confirmation = this.offlineConfirmation();
    if (!confirmation) {
      return;
    }

    this.blockedOfflinePrintUrl.set(
      openPrintWindow(`/sales/${confirmation.clientSaleId}/print?template=thermal&offline=1`),
    );
  }
}
