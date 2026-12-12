import { type Subscription, take } from 'rxjs';
import type { SellableGoodsDto, SalePreviewDto } from '../services/sale.models';
import { effect, runInInjectionContext, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

import { NewSalePageStateService } from './new-sale-page.state.service';
import { sameOwner } from '../../../core/context/shop-scope';
import type { CheckoutScope } from '../services/checkout-intent.service';
import { goodsSellableToBatch } from '../utils/sellable-goods.mapper';

export abstract class NewSalePageLifecycleService extends NewSalePageStateService {
  async refreshSaleLicence(): Promise<void> {
    const previous = this.saleLicenceMessage();
    const applied = await this.saleLicence.refresh();
    if (applied && previous && this.saleLicenceMessage() !== previous && this.serverError() === previous) {
      this.salesFacade.clearError();
    }
  }

  onInit(): void {
    if (this.initialized) {
      return;
    }
    this.initialized = true;

    const offlineClockId = setInterval(() => {
      this.nowTick.set(Date.now());
    }, this.offlineClockIntervalMs);
    this.destroyRef.onDestroy(() => {
      clearInterval(offlineClockId);
      this.cancelBarcodeSearches();
    });

    this.salesFacade.clearError();
    this.salesFacade.clearMutationStatus();

    this.bindCheckoutForms();
    this.watchServerUpdates();
    runInInjectionContext(this.injector, () => {
      this.watchLicenceAndSubmission();
      this.watchExpiryAndPayment();
      this.watchCartAndScope();
      this.watchPreviewInputs();
    });
  }

  private bindCheckoutForms(): void {
    this.customerForm.controls.customerName.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.onCustomerNameEdited(value));

    this.paymentMethodValue.set(this.paymentForm.controls.paymentMethod.value);
    this.paidAmountValue.set(this.paymentForm.controls.paidAmount.value);
    this.dueAmountValue.set(this.paymentForm.controls.dueAmount.value);

    this.paymentForm.controls.paymentMethod.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        this.paymentMethodValue.set(value);
      });

    this.paymentForm.controls.paidAmount.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        this.paidAmountValue.set(value);
        if (this.isSyncingPaymentControls) {
          return;
        }

        this.lastEditedPaymentField.set('paid');
        this.syncPaymentSplitFromPaid(value);
      });

    this.paymentForm.controls.dueAmount.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        this.dueAmountValue.set(value);
        if (this.isSyncingPaymentControls) {
          return;
        }

        this.lastEditedPaymentField.set('due');
        this.syncPaymentSplitFromDue(value);
      });
  }

  private watchServerUpdates(): void {
    const handlePreviewApplied = (
      preview: SalePreviewDto,
      oldPreview: SalePreviewDto | null,
    ): void => {
      this.detectAndHighlightChangedRows(oldPreview, preview);
      this.revalidateDiscountsAgainstPreview();
    };

    this.salePreview.refreshOnlinePreview({
      destroyRef: this.destroyRef,
      getCart: () => this.cart(),
      getServiceCart: () => this.serviceCart(),
      getSaleDiscount: () => ({ type: this.saleDiscountType(), value: this.saleDiscountValue() }),
      onPreviewApplied: handlePreviewApplied,
    });

    this.salePreview.refreshOnServerUpdate({
      destroyRef: this.destroyRef,
      getCart: () => this.cart(),
      getServiceCart: () => this.serviceCart(),
      getSaleDiscount: () => ({ type: this.saleDiscountType(), value: this.saleDiscountValue() }),
      onPreviewApplied: handlePreviewApplied,
    });

    // Subscribe to server updates and trigger immediate preview refresh (no debounce)
    this.shopUpdatesService.updates$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((update) => {
        const cart = this.cart();
        const serviceCart = this.serviceCart();
        if (cart.length === 0 && serviceCart.length === 0) {
          return;
        }

        // Show notification for incoming update
        this.updateNotificationText.set(
          `sales.newSale.shopUpdate.${this.getEventNotificationKey(update.eventType)}`,
        );
        this.showUpdateNotification.set(true);
        setTimeout(() => this.showUpdateNotification.set(false), 2000);

        // Immediately trigger preview refresh for server updates
        this.salePreview.triggerServerUpdateRefresh();
      });

    // Intent changes from this tab's effects or other tabs keep the pending list current.
    this.checkoutIntents.changes$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => void this.refreshPendingCheckouts());

    void this.shopUpdatesService.startConnection();
  }

  private watchLicenceAndSubmission(): void {
    effect(() => {
      if (this.activeShopId() && !this.isOfflineMode()) {
        void untracked(() => this.refreshSaleLicence());
      }
    });

    effect(() => {
      const total = this.totalAmount();
      if (untracked(() => this.appliedCreditNotes().length) > 0) {
        if (total <= 0) {
          this.clearAppliedCreditNotes();
        } else {
          this.reconcileAppliedCreditNotesAgainstCartTotal();
        }
      }
    });

    effect(() => {
      if (this.serverError() === 'errors.sales.taxProfileChanged') {
        untracked(() => {
          this.activeCheckoutIntentId.set(null);
          this.lastEditedPaymentField.set('paid');
          this.gstContext.refresh();
          this.salePreview.triggerServerUpdateRefresh();
        });
      }
    });

    effect(() => {
      if (this.lastMutationSucceeded()) {
        const type = this.lastMutationType();
        if (type === 'record-sale') {
          const recordedIntentId = this.lastRecordedIntentId();
          const activeIntentId = untracked(() => this.activeCheckoutIntentId());
          void untracked(() => this.refreshPendingCheckouts());
          if (recordedIntentId && recordedIntentId !== activeIntentId) {
            // A late answer for a checkout this cart no longer owns (detached, or from another
            // user/shop scope): it is stored against its own intent, and must not clear this cart.
            this.salesFacade.clearMutationStatus();
            return;
          }
          this.activeCheckoutIntentId.set(null);
          this.showConfirmation.set(true);
          queueMicrotask(() => this.resetTransientState());
          return;
        } else {
          this.salesFacade.clearMutationStatus();
          void this.router.navigate(['/sales']);
        }
      }
    });
  }

  private watchExpiryAndPayment(): void {
    effect(() => {
      this.nowTick();
      const preview = this.checkoutPreview();
      this.expiryBusinessTimeZone();
      if (
        preview?.expiryDecisions?.length &&
        this.expiryBusinessTimeZone() &&
        !this.expiryPreviewIsCurrent()
      )
        untracked(() => {
          this.availableBatches.set([]);
          this.availableSellables.set([]);
          this.selectedSellable.set(null);
          this.salePreview.triggerServerUpdateRefresh();
        });
    });
    effect(() => {
      const total = this.totalAmount();
      if (this.lastEditedPaymentField() === 'paid') {
        this.syncPaymentSplitFromPaid(this.paymentForm.controls.paidAmount.value, total);
      } else {
        this.syncPaymentSplitFromDue(this.paymentForm.controls.dueAmount.value, total);
      }
    });

    effect(() => {
      const dueControl = this.paymentForm.controls.dueAmount;

      if (this.isOfflineMode() || this.canUseCredit()) {
        if (dueControl.disabled) {
          dueControl.enable({ emitEvent: false });
        }
        return;
      }

      this.enforceNoCustomerCreditRestrictions();
    });
  }

  private watchCartAndScope(): void {
    // The cart, the customer, discounts, credit notes and the checkout on this page belong to
    // the user and shop they were started under. When that owner changes, the cart is saved
    // under its owner and cleared (a no-op when the shop context already detached it), the rest
    // of the page is reset, and the next owner's draft is loaded. A checkout keeps its stored
    // intent; it is only detached from this page.
    let loadedOwner: CheckoutScope | null = null;
    effect(() => {
      const owner = this.checkoutScope();
      untracked(() => {
        if (loadedOwner && !sameOwner(loadedOwner, owner)) {
          void this.cartState.detach();
          this.resetTransientState();
        }
        loadedOwner = owner;

        const active = this.activeCheckoutIntent();
        if (active && (active.userId !== owner.userId || active.shopId !== owner.shopId)) {
          this.activeCheckoutIntentId.set(null);
        }

        void this.cartState
          .loadPersistedCart(owner, this.cartRetentionMs, (row) => {
            this.applyProductDefaultsForLine(row.clientLineKey, row.itemName, row.barcode);
          })
          .then(() => this.refreshPendingCheckouts());
      });
    });

    // Saved under the owner the rows were loaded for, never under whichever shop is active now.
    effect(() => {
      this.cart();
      this.serviceCart();
      if (!this.cartBootstrapped()) {
        return;
      }

      void this.cartState.persistCart();
    });

    // Load device settings and snapshot info reactively
    effect(() => {
      this.activeShopId();
      this.isOfflineMode();
      void this.offlineSaleState.refreshSnapshot();
    });

  }

  private watchPreviewInputs(): void {
    // Schedule preview whenever cart changes (after bootstrap). Item-level discount
    // edits always go through cart mutations, so they reach this effect automatically.
    effect(() => {
      const cart = this.cart();
      const serviceCart = this.serviceCart();
      const offline = this.isOfflineMode();
      this.isOfflineEligible();
      this.snapshotCompletedAt();
      if (offline) {
        this.tillContext.capability();
        this.tillContext.selected();
        this.selectedCustomerId();
      } else {
        this.gstContext.salesGstMode();
      }
      this.saleDiscountType();
      this.saleDiscountValue();
      if (!this.cartBootstrapped()) {
        return;
      }
      const hasOverrideErrors = !offline && untracked(() => this.revalidateLineOverrides(cart));
      if (cart.length === 0 && serviceCart.length === 0) {
        this.salePreview.clearPreviewState();
        return;
      }
      if (hasOverrideErrors) {
        this.salePreview.markPreviewInvalid('sales.newSale.overrides.invalid');
        return;
      }
      this.salePreview.clearPreviewError();
      if (offline) {
        if (this.isOfflineEligible()) {
          void untracked(() => this.refreshOfflinePreview(cart));
        } else {
          this.salePreview.clearPreviewState();
        }
        return;
      }
      this.salePreview.triggerPreview();
    });
  }

  protected onCustomerNameEdited(value: string): void {
    const typedName = value.trim().toLowerCase();
    const selectedName = this.selectedCustomerName();

    if (!typedName || !selectedName || typedName !== selectedName) {
      this.selectedCustomerId.set(null);
      this.selectedCustomerName.set(null);
      this.selectedCustomer.set(null);
      if (!this.isOfflineMode()) {
        this.enforceNoCustomerCreditRestrictions();
      }
    }
  }

  private readonly pendingScans = new Set<Subscription>();
  protected latestSearch?: symbol;

  protected cancelBarcodeSearches(): void {
    this.latestSearch = undefined;
    for (const scan of this.pendingScans) {
      scan.unsubscribe();
    }
  }

  async onBarcodeSearch(): Promise<void> {
    const search = Symbol();
    this.latestSearch = search;
    const searchTerm = this.searchInput().trim();
    if (!searchTerm) return;

    if (this.isOfflineMode() && this.isOfflineEligible()) {
      await this.searchOfflineCatalog(searchTerm);
      return;
    }

    this.batchSearchError.set('');
    this.isSearchingBatches.set(true);
    this.availableBatches.set([]);
    this.availableSellables.set([]);

    // Every submitted scan can add an item. Only the latest owns the input, picker and errors.
    const scan = this.saleService.getSellables(searchTerm).pipe(take(1)).subscribe({
      next: (sellables) => {
        if (sellables.length === 1) {
          const sellable = sellables[0];
          if (sellable.kind === 'Goods') {
            if (!this.addScannedGoods(sellable, search)) return;
          } else {
            this.cartState.addServiceToCart(sellable);
          }
          if (search === this.latestSearch) this.resetSearchAndPickerState();
          return;
        }

        if (search !== this.latestSearch) return;
        if (sellables.length === 0) {
          this.batchSearchError.set('sales.newSale.noBatchesFound');
          return;
        }
        if (sellables.every((s) => s.kind === 'Goods')) {
          this.availableBatches.set(sellables.map(goodsSellableToBatch));
        } else {
          this.availableSellables.set(sellables);
        }
        this.showBatchPicker.set(true);
      },
      error: () => {
        if (search === this.latestSearch) this.batchSearchError.set('sales.newSale.searchError');
      },
    });
    this.pendingScans.add(scan);
    scan.add(() => {
      this.pendingScans.delete(scan);
      this.isSearchingBatches.set(this.pendingScans.size > 0);
    });
  }

  private addScannedGoods(sellable: SellableGoodsDto, search: symbol): boolean {
    const batch = goodsSellableToBatch(sellable);
    if (sellable.sellability?.allowed === false || sellable.availableQuantity === 0) {
      if (search === this.latestSearch) {
        this.availableSellables.set([sellable]);
        this.availableBatches.set([batch]);
        this.showBatchPicker.set(true);
      }
      return false;
    }

    const result = this.cartState.addBatchToCart(batch, 1);
    if (!result.added) {
      if (search !== this.latestSearch) return false;
      if (
        result.refusal === 'exceedsStock' &&
        (batch.quantityScale ?? 0) > 0 &&
        this.remainingStock(batch) > 0
      ) {
        // Less than one unit of a weighed item is left: let the cashier enter the part quantity.
        this.availableBatches.set([batch]);
        this.showBatchPicker.set(true);
      } else {
        this.showQuantityRefusal(result.refusal ?? 'exceedsStock', batch);
      }
      return false;
    }
    if (result.addedLineKey) {
      this.applyProductDefaultsForLine(result.addedLineKey, batch.itemName, batch.barcode);
    }
    return true;
  }
}
