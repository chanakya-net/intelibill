import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnDestroy,
  OnInit,
  afterNextRender,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbShortcutRegistryService,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideInfo,
  LucideRefreshCw,
} from '@lucide/angular';

import { AffectedSaleItem } from '../../../core/i18n/api-error-message.service';
import { BarcodeDetection } from '../../../core/services/barcode-detector.service';
import { OfflineSalesSnapshotIndexedDbService } from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { BarcodeScannerDialogComponent } from '../../../shared/components/barcode-scanner-dialog.component';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { millisecondsUntilShopDateChange } from '../../expiry/services/expiry-policy-evaluator';
import { ExpiryPolicyService } from '../../expiry/services/expiry-policy.service';
import { AvailableBatchDto } from '../../inventory/services/inventory.models';
import { BatchPickerDialogComponent } from '../components/new-sale/batch-picker-dialog.component';
import { BatchSearchBarComponent } from '../components/new-sale/batch-search-bar.component';
import { CartCheckoutSummaryComponent } from '../components/new-sale/cart-checkout-summary.component';
import {
  CartLineNumberEvent,
  CartLineTextEvent,
  CartQuantityChangedEvent,
  CartTableComponent,
} from '../components/new-sale/cart-table.component';
import { OfflineStatusBannerComponent } from '../components/new-sale/offline-status-banner.component';
import { SaleConfirmationDialogComponent } from '../components/new-sale/sale-confirmation-dialog.component';
import { SaleCreditPanelComponent } from '../components/new-sale/sale-credit-panel.component';
import {
  CustomerDto,
  SaleCustomerSectionComponent,
} from '../components/new-sale/sale-customer-section.component';
import { SalePaymentSectionComponent } from '../components/new-sale/sale-payment-section.component';
import { PaymentMethod, SellableDto } from '../services/sale.models';
import { isValidShopZone } from '../utils/offline-sales-snapshot.schema';
import { NewSalePageCoordinatorService } from './new-sale-page.coordinator.service';

@Component({
  selector: 'app-new-sale-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BarcodeScannerDialogComponent,
    BatchPickerDialogComponent,
    BatchSearchBarComponent,
    CartCheckoutSummaryComponent,
    CartTableComponent,
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbKbdComponent,
    LocaleInstantPipe,
    LocaleMoneyPipe,
    LucideAlertTriangle,
    LucideInfo,
    LucideRefreshCw,
    OfflineStatusBannerComponent,
    ReactiveFormsModule,
    SaleConfirmationDialogComponent,
    SaleCreditPanelComponent,
    SaleCustomerSectionComponent,
    SalePaymentSectionComponent,
    TranslocoPipe,
  ],
  providers: [NewSalePageCoordinatorService],
  templateUrl: './new-sale-page.component.html',
  styleUrl: './new-sale-page.component.scss',
})
export class NewSalePageComponent implements OnInit, OnDestroy {
  readonly vm = inject(NewSalePageCoordinatorService);
  private readonly expiryPolicies = inject(ExpiryPolicyService);
  private readonly expirySnapshots = inject(OfflineSalesSnapshotIndexedDbService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });

  readonly validationRequested = signal(false);
  readonly invalidCheckoutFieldId = signal<string | null>(null);
  private rolloverTimer?: ReturnType<typeof setTimeout>;

  get checkoutValidationMessage(): string {
    return (
      this.vm.paymentSplitError() ||
      (this.validationRequested() && (this.vm.customerForm.invalid || this.vm.paymentForm.invalid)
        ? 'sales.newSale.validationSummary'
        : '')
    );
  }

  ngOnInit(): void {
    this.vm.onInit();
    this.registerScreenShortcuts();
    this.subscribeToShopTimeZone();
  }

  ngOnDestroy(): void {
    if (this.rolloverTimer) {
      clearTimeout(this.rolloverTimer);
    }
    this.vm.onDestroy();
  }

  private t(key: string): string {
    try {
      return this.injector.get(TranslocoService, null)?.translate(key) ?? key;
    } catch {
      return key;
    }
  }

  private registerScreenShortcuts(): void {
    if (!this.shortcuts) {
      return;
    }
    const group = this.t('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'pos-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.t('sales.newSale.scanItem'),
          group,
          run: () => this.focusSelector('app-batch-search-bar input'),
        },
        {
          id: 'pos-focus-customer',
          keys: 'F4',
          displayKeys: ['F4'],
          label: this.t('sales.newSale.customerName'),
          group,
          allowInInputs: true,
          run: () => this.focusSelector('app-sale-customer-section input'),
        },
        {
          id: 'pos-cycle-payment',
          keys: 'F8',
          displayKeys: ['F8'],
          label: this.t('sales.newSale.paymentMethod'),
          group,
          allowInInputs: true,
          run: () => this.cyclePaymentMethod(),
        },
        {
          id: 'pos-submit-sale',
          keys: 'Mod+Enter',
          label: this.t('sales.newSale.recordSale'),
          group,
          allowInInputs: true,
          enabled: () => this.canSubmitSaleShortcut(),
          run: () => this.onPaymentSubmitRequested(),
        },
      ],
      this.destroyRef,
    );
  }

  private focusSelector(selector: string): void {
    const input = this.element.nativeElement.querySelector<HTMLInputElement>(selector);
    input?.focus();
    input?.select();
  }

  private cyclePaymentMethod(): void {
    const methods = this.vm.paymentMethodsForSelection();
    if (methods.length === 0) {
      return;
    }
    const current = this.vm.selectedPaymentMethod();
    const index = methods.findIndex((option) => option.label === current);
    const next = methods[(index + 1) % methods.length];
    if (next) {
      this.vm.onPaymentMethodChanged(next.label);
    }
  }

  private canSubmitSaleShortcut(): boolean {
    const hasItems = this.vm.cart().length + this.vm.serviceCart().length > 0;
    const submitting = this.vm.isOfflineMode()
      ? this.vm.isOfflineSubmitting()
      : this.vm.isSubmitting();
    const blocked = !!this.vm.saleLicenceMessage();
    return hasItems && !submitting && !blocked && !this.vm.showBatchPicker();
  }

  private watchShopDate(zone: string): void {
    if (this.rolloverTimer) {
      clearTimeout(this.rolloverTimer);
    }
    this.rolloverTimer = setTimeout(
      () => {
        this.vm.invalidateExpiryCatalog();
        this.watchShopDate(zone);
      },
      millisecondsUntilShopDateChange(Date.now(), zone),
    );
  }

  private subscribeToShopTimeZone(): void {
    this.expiryPolicies
      .businessTimeZone()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (zone) => {
          if (isValidShopZone(zone)) {
            this.vm.expiryBusinessTimeZone.set(zone);
            this.watchShopDate(zone);
          }
        },
        error: () => {
          const shopId = this.vm.activeShopId();
          if (shopId) {
            void this.expirySnapshots
              .getUsableSnapshotInfo(shopId)
              .then((snapshot) => {
                if (
                  this.vm.activeShopId() === shopId &&
                  snapshot?.schemaVersion === 4 &&
                  isValidShopZone(snapshot.businessTimeZoneId)
                ) {
                  this.vm.expiryBusinessTimeZone.set(snapshot.businessTimeZoneId);
                  this.watchShopDate(snapshot.businessTimeZoneId);
                }
              })
              .catch(() => {});
          }
        },
      });

    this.expiryPolicies.changed$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.vm.invalidateExpiryCatalog();
    });
  }

  onBatchSearchTermChanged(value: string): void { this.vm.onBatchSearchTermChanged(value); }
  onBatchSearchSuggestionFilter(value: string): void { this.vm.onBatchSearchSuggestionFilter(value); }
  onSearchSuggestionSelected(value: string): void { this.vm.onSearchSuggestionSelected(value); }
  onBatchSearchRequested(value: string): void { this.vm.onBatchSearchRequested(value); }
  onOpenBatchPicker(): void { this.vm.onOpenBatchPicker(); }
  openScanner(): void { this.vm.openScanner(); }
  onBatchQuantityChanged(quantity: number): void { this.vm.onBatchQuantityChanged(quantity); }
  onBatchPickerBatchSelected(batch: SellableDto): void { this.vm.onBatchPickerBatchSelected(batch); }
  onQuickProductTileSelected(batch: AvailableBatchDto): void { this.vm.onQuickProductTileSelected(batch); }
  onBatchPickerClosed(): void { this.vm.onBatchPickerClosed(); }
  onScannerVisibilityChange(visible: boolean): void { this.vm.onScannerVisibilityChange(visible); }
  onScannedBarcode(detection: BarcodeDetection): void { this.vm.onScannedBarcode(detection); }
  onClearCart(): void { this.vm.onClearCart(); }
  onCartTableQuantityChanged(event: CartQuantityChangedEvent): void { this.vm.onCartTableQuantityChanged(event); }
  onCartTableItemRemoved(itemId: string): void { this.vm.onCartTableItemRemoved(itemId); }
  onCartTableServiceUnitPriceChanged(event: CartLineNumberEvent): void { this.vm.onCartTableServiceUnitPriceChanged(event); }
  onCartTableHsnCodeChange(event: CartLineTextEvent): void { this.vm.onCartTableHsnCodeChange(event); }
  onCartTableTaxRateChange(event: CartLineNumberEvent): void { this.vm.onCartTableTaxRateChange(event); }
  onCartTableDiscountTypeChange(event: CartLineNumberEvent): void { this.vm.onCartTableDiscountTypeChange(event); }
  onCartTableDiscountValueChange(event: CartLineTextEvent): void { this.vm.onCartTableDiscountValueChange(event); }
  onCartTableLineDiscountEditorToggled(itemId: string): void { this.vm.onCartTableLineDiscountEditorToggled(itemId); }
  onCustomerSectionSelected(customer: CustomerDto | null): void { this.vm.onCustomerSectionSelected(customer); }
  onCustomerSectionSearchCustomers(query: string): void { this.vm.onCustomerSectionSearchCustomers(query); }
  onPaymentMethodChanged(method: PaymentMethod): void { this.vm.onPaymentMethodChanged(method); }
  onPaymentPaidAmountChanged(value: number | null): void { this.vm.onPaymentPaidAmountChanged(value); }
  onPaymentDueAmountChanged(value: number | null): void { this.vm.onPaymentDueAmountChanged(value); }
  onSaleDiscountTypeChange(type: 0 | 1 | 2): void { this.vm.onSaleDiscountTypeChange(type); }
  onSaleDiscountValueChange(value: number | null | undefined): void { this.vm.onSaleDiscountValueChange(value); }
  onCreditNoteCodeChanged(code: string): void { this.vm.onCreditNoteCodeChange(code); }
  onCreditNoteVerifyRequested(): void { void this.vm.onVerifyCreditNote(); }
  onCreditNoteCustomerMismatchConfirmedChanged(confirmed: boolean): void {
    this.vm.onCreditNoteCustomerMismatchConfirmedChange(confirmed);
  }
  onCreditNoteCustomerMismatchCancelled(): void { this.vm.onCreditNoteCustomerMismatchCancelled(); }

  onJumpToCartLine(item: AffectedSaleItem): void {
    const key = this.vm.resolveAffectedLineKey(item);
    if (!key) return;
    const rows = this.element.nativeElement.querySelectorAll<HTMLElement>('[data-cart-line-key]');
    const target = Array.from(rows).find((row) => row.dataset['cartLineKey'] === key);
    target?.scrollIntoView?.({ behavior: 'smooth', block: 'center' });
    this.vm.flashCartRow(key);
  }

  onPaymentSubmitRequested(): void {
    this.validationRequested.set(true);
    this.vm.onPaymentSubmitRequested();
    afterNextRender(
      () => {
        const summary = this.element.nativeElement.querySelector<HTMLElement>(
          '[data-checkout-error-summary]',
        );
        if (!summary) {
          return;
        }
        const field = this.element.nativeElement.querySelector<HTMLInputElement>(
          'app-sale-payment-section input[aria-invalid="true"], app-sale-customer-section input[aria-invalid="true"], input.ng-invalid',
        );
        this.invalidCheckoutFieldId.set(field?.id || null);
        summary.focus();
      },
      { injector: this.injector },
    );
  }
}
