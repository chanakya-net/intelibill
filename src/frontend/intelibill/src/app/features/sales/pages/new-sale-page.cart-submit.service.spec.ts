/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { NewSalePageOfflineFlowService } from './new-sale-page.offline-flow.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { disabledTillProviders } from '../../../../tests/tills/disabled-till.providers';
import '@angular/compiler';
import { Injectable, signal } from '@angular/core';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import { TranslocoService } from '@jsverse/transloco';
import { ReactiveFormsModule } from '@angular/forms';
import { EMPTY, of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import { NetworkStatusService } from '../../../core/services/network-status.service';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { ShopUpdatesSignalRService } from '../../../core/services/shop-updates-signalr.service';
import { CustomersFacade } from '../../customers/state/customers.facade';
import { InventoryService } from '../../inventory/services/inventory.service';
import { OfflineSaleStateService } from '../services/offline-sale-state.service';
import { SalesCartIndexedDbService } from '../../../core/storage/sales-cart-indexeddb.service';
import { SaleCartStateService } from '../services/sale-cart-state.service';
import { SalePreviewService } from '../services/sale-preview.service';
import { SaleService } from '../services/sale.service';
import { SalesFacade } from '../state/sales.facade';
import { SaleLicenceGateService } from '../services/sale-licence-gate.service';
import { CheckoutIntentService } from '../services/checkout-intent.service';
import { NewSalePageCartSubmitService } from './new-sale-page.cart-submit.service';
import { requiredValue } from '../../../../../tests/helpers/required-value';

@Injectable()
class TestCartSubmitService extends NewSalePageCartSubmitService {
  override onAddToCart(): void {}
  override onIncreaseCartItem(): void {}
  override onDecreaseCartItem(): void {}
  override onRemoveCartItem(): void {}
  override onRemoveServiceItem(): void {}
  override onServiceItemPriceChange(): void {}
  override onServiceItemQuantityChange(): void {}
  override onQuickProductTileSelected(): void {}
  override canIncreaseCartItem(): boolean {
    return false;
  }
  override hasTax(): boolean {
    return false;
  }
  override getLineSubtotal(): number {
    return 0;
  }
  override getLineTaxAmount(): number {
    return 0;
  }
  override getLineTotal(): number {
    return 0;
  }
  override getUnitSubtotal(): number {
    return 0;
  }
  override getUnitTaxAmount(): number {
    return 0;
  }
  override getUnitFinalPrice(): number {
    return 0;
  }
  override async onSubmit(): Promise<void> {
    return super.onSubmit();
  }
  override createSaleIdempotencyKey(): string {
    return 'test-key';
  }
  override onCancel(): void {}
  override toggleSaleDiscountEditor(): void {}
  override onSaleDiscountTypeChange(): void {}
  override onSaleDiscountValueChange(): void {}
  override isSaleDiscountEligible(): boolean {
    return false;
  }
  override getPreviewLine(): null {
    return null;
  }
  override toggleLineDiscountEditor(): void {}
  override isLineDiscountEditorOpen(): boolean {
    return false;
  }
  override getCartItemDiscountError(): string {
    return '';
  }
  override getCartItemHsnError(): string {
    return '';
  }
  override getCartItemTaxError(): string {
    return '';
  }
  override getPaymentMethodLabel() {
    return 'Cash' as const;
  }
  override onCartItemDiscountTypeChange(): void {}
  override onCartItemDiscountValueChange(): void {}
  override onCartItemTaxRateChange(): void {}
  override getLineDiscountLimits(): { maxFlat: number; maxPercent: number } {
    return { maxFlat: 0, maxPercent: 0 };
  }
  override getSaleDiscountLimits(): { isEligible: boolean; maxFlat: number; maxPercent: number } {
    return { isEligible: false, maxFlat: 0, maxPercent: 0 };
  }
  override revalidateDiscountsAgainstPreview(): void {}
  override revalidateLineOverrides(): boolean {
    return false;
  }
  override getBlockingCartValidationErrorKey(): string | null {
    return null;
  }
  override normalizeHsnCode(): string | null {
    return null;
  }
  override normalizeAmount(): number {
    return 0;
  }
  override toFiniteAmount(value: number | null | undefined): number {
    return Number(value ?? 0);
  }
  override roundAmount(value: number): number {
    return value;
  }
  override areAmountsEqual(left: number, right: number): boolean {
    return left === right;
  }
  override syncPaymentSplitFromPaid(): void {}
  override syncPaymentSplitFromDue(): void {}
  override enforceNoCustomerCreditRestrictions(): void {}
  override resetSearchAndPickerState(): void {}
  override applyProductDefaultsForLine(): void {}
  override getEventNotificationKey(): string {
    return 'test';
  }
  override detectAndHighlightChangedRows(): void {}
  override resetTransientState(): void {}
  override async searchOfflineCatalog(): Promise<void> {}
  override async refreshOfflinePreview(): Promise<void> {}
  override async onOfflineSubmit(): Promise<void> {
    this.offlineSubmitCalls++;
  }
  offlineSubmitCalls = 0;
  override printA4(): void {}
  override printThermal(): void {}
  override printOfflineA4(): void {}
  override printOfflineThermal(): void {}
}

function buildService() {
  TestBed.resetTestingModule();

  const route = { snapshot: { queryParamMap: convertToParamMap({}) } };
  const router = { navigate: vi.fn().mockResolvedValue(true) };
  const cart = createTestCart();
  const recordSale = vi.fn();
  const licenceDenial = signal<string | null>(null);
  const checkoutRecovered = vi.fn();
  const { storedIntents, checkoutIntents } = createCheckoutIntents();
  const session = signal({ activeShopId: 'shop-1', user: { id: 'user-1' } });

  TestBed.configureTestingModule({
    imports: [ReactiveFormsModule],
    providers: [
      ...disabledTillProviders(),
      TestCartSubmitService,
      { provide: ActivatedRoute, useValue: route },
      { provide: Router, useValue: router },
      { provide: AuthService, useValue: { session } },
      { provide: CheckoutIntentService, useValue: checkoutIntents },
      { provide: SaleLicenceGateService, useValue: { blockingMessage: licenceDenial } },
      ...catalogueProviders(),
      {
        provide: SalesFacade,
        useValue: {
          submitting: signal(false),
          errorMessage: signal(''),
          lastMutationSucceeded: signal(false),
          lastMutationType: signal(null),
          lastRecordedSale: signal(null),
          lastRecordedIntentId: signal(null),
          recordSale,
          checkoutRecovered,
        },
      },
      {
        provide: SalesCartIndexedDbService,
        useValue: {
          loadOfflineCheckoutId: vi.fn().mockResolvedValue(null),
          reserveOfflineCheckoutId: vi.fn().mockResolvedValue('offline-checkout'),
        },
      },
      {
        provide: SaleCartStateService,
        useValue: {
          persistCart: vi.fn(async () => true),
          cart,
          serviceCart: signal([]),
          cartBootstrapped: signal(false),
          onClearCart: vi.fn(),
          getServiceLineSubtotal: vi.fn(() => 0),
          getServiceLineTaxAmount: vi.fn(() => 0),
          getServiceLineTotal: vi.fn(() => 0),
        },
      },
      salePreviewProvider(),
      offlineSalesProvider(),
      {
        provide: SaleService,
        useValue: {},
      },
    ],
  });

  const service = TestBed.inject(TestCartSubmitService);
  return { service, recordSale, checkoutIntents, storedIntents, session, cart, checkoutRecovered, licenceDenial };
}

function catalogueProviders() {
  return [
    { provide: NetworkStatusService, useValue: { canReachApi: vi.fn(() => true) } },
    {
      provide: ProductCatalogSyncService,
      useValue: { filterByName: vi.fn(() => []), filterByBarcode: vi.fn(() => []) },
    },
    {
      provide: ShopUpdatesSignalRService,
      useValue: { updates$: EMPTY, reconnected$: EMPTY, startConnection: vi.fn(), stopConnection: vi.fn() },
    },
    {
      provide: CustomersFacade,
      useValue: {
        allCustomers: signal([]),
        loadingCustomers: signal(false),
        loadCustomers: vi.fn(),
      },
    },
    { provide: InventoryService, useValue: {} },
    { provide: TranslocoService, useValue: { getActiveLang: () => 'en' } },
  ];
}

function createCheckoutIntents() {
  const storedIntents = new Map<string, {
    intentId: string;
    shopId: string;
    userId: string;
    status: string;
    createdAt: string;
    request: unknown;
  }>();
  const checkoutIntents = {
    prepare: vi.fn(async (scope: { userId: string; shopId: string }, request: {
      idempotencyKey: string;
      expectedTaxProfileRevision?: number;
      expiryApprovals: { reason: string }[];
    }) => {
      const intent = {
        intentId: `intent-${storedIntents.size + 1}`,
        userId: scope.userId,
        shopId: scope.shopId,
        idempotencyKey: request.idempotencyKey,
        request,
        status: 'prepared',
        createdAt: new Date(storedIntents.size).toISOString(),
      };
      storedIntents.set(intent.intentId, intent);
      return intent;
    }),
    loadUnresolved: vi.fn(async (scope: { userId: string; shopId: string }) =>
      [...storedIntents.values()].filter(
        (intent) =>
          intent.userId === scope.userId &&
          intent.shopId === scope.shopId &&
          ['prepared', 'sending', 'uncertain'].includes(intent.status),
      ),
    ),
    get: vi.fn(async (intentId: string) => storedIntents.get(intentId) ?? null),
    recover: vi.fn(),
    changes$: EMPTY,
  };
  return { storedIntents, checkoutIntents };
}

function createTestCart() {
  return signal([
    {
      barcode: 'SKU-1',
      batchNumber: 'B1',
      itemName: 'Test Item',
      quantity: 1,
      costPrice: 10,
      salesPrice: 100,
      mrp: 100,
      taxRatePercent: 5,
      taxIncluded: false,
      expiryDate: null,
      inventoryBatchId: 'batch-1',
      clientLineKey: 'line-1',
      itemDiscountType: 0,
      itemDiscountValue: 0,
      itemId: 'item-1',
      hsnCode: null,
    },
  ]);
}

function offlineSalesProvider() {
  return {
    provide: OfflineSaleStateService,
    useValue: {
      offlineDeviceSettings: signal(null),
      snapshotCompletedAt: signal(null),
      offlinePendingCount: signal(0),
      offlineNeedsReviewCount: signal(0),
      offlineInvoiceRemaining: signal(0),
      offlineCatalog: signal([]),
      offlineCustomers: signal([]),
      searchOfflineCatalog: vi.fn(),
      buildOfflinePreview: vi.fn(),
      submitOfflineSale: vi.fn(),
      findIssuedCheckout: vi.fn().mockResolvedValue(null),
      refreshSnapshot: vi.fn(),
    },
  };
}

function salePreviewProvider() {
  return {
    provide: SalePreviewService,
    useValue: {
      checkoutPreview: signal({
        totalAmount: 300,
        totalTaxableAmount: 300,
        totalTaxAmount: 0,
        totalDiscountAmount: 0,
        saleLevelEligibleSubtotal: 300,
        configuredSaleRule: null,
        lines: [],
        infos: [],
        warnings: [],
      }),
      isPreviewLoading: signal(false),
      previewError: signal(''),
      expiryApprovalReason: signal(''),
      beginPreviewRequest: vi.fn(() => 1),
      finishPreviewRequest: vi.fn(),
      refreshOnlinePreview: vi.fn(),
      refreshOnServerUpdate: vi.fn(),
      clearPreviewState: vi.fn(),
      triggerServerUpdateRefresh: vi.fn(),
      clearPreviewError: vi.fn(),
      markPreviewInvalid: vi.fn(),
    },
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('NewSalePageCartSubmitService', () => {
  it.each([true, false])('ignores the old offline checkout result after scope changes (success=%s)', async (ok) => {
    const { service } = buildService();
    const offline = TestBed.inject(OfflineSaleStateService);
    const context = TestBed.inject(ShopContextService);
    vi.mocked(offline.submitOfflineSale).mockImplementation(async () => {
      context.transition({ shopId: 'other', userId: 'other' }, 'scope', () => {});
      service.paymentSplitError.set('new scope error');
      service.offlinePermitEndedAt.set('new scope deadline');
      return ok ? { ok: true, confirmation: { invoiceNumber: 'old', grandTotal: 10, clientSaleId: 'old' } }
        : { ok: false, errorKey: 'old scope error' };
    });
    const reset = vi.spyOn(service, 'resetTransientState');
    await NewSalePageOfflineFlowService.prototype.onOfflineSubmit.call(service);
    expect(reset).not.toHaveBeenCalled();
    expect(offline.refreshSnapshot).not.toHaveBeenCalled();
    expect(service.showOfflineConfirmation()).toBe(false);
    expect(service.paymentSplitError()).toBe('new scope error');
    expect(service.offlinePermitEndedAt()).toBe('new scope deadline');
  });

  it('waits for all submitted barcode lookups before allowing checkout', async () => {
    const { service, recordSale } = buildService();
    service.paymentForm.controls.paidAmount.setValue(300);
    service.paymentForm.controls.dueAmount.setValue(0);
    service.isSearchingBatches.set(true);
    await service.onSubmit();
    expect(recordSale).not.toHaveBeenCalled();
    service.isSearchingBatches.set(false);
    await service.onSubmit();
    expect(recordSale).toHaveBeenCalledOnce();
  });

  it('blocks submission when customer details are invalid', async () => {
    const { service, recordSale } = buildService();
    service.offlinePermitEndedAt.set('old deadline');
    service.customerForm.controls.customerPhone.setValue('invalid-phone');

    await service.onSubmit();

    expect(service.offlinePermitEndedAt()).toBe('');
    expect(service.customerForm.controls.customerPhone.touched).toBe(true);
    expect(recordSale).not.toHaveBeenCalled();
  });

  it('submits sale when payment split matches payable amount after credit notes', async () => {
    const { service, recordSale } = buildService();

    service.appliedCreditNotes.set([
      {
        creditNoteId: 'cn-1',
        code: 'CN-001',
        availableBalance: 100,
        expiresAt: null,
        status: 'Active',
        amount: 50,
      },
    ]);

    service.paymentForm.controls.paidAmount.setValue(250);
    service.paymentForm.controls.dueAmount.setValue(0);

    await service.onSubmit();

    expect(service.paymentSplitError()).toBe('');
    expect(recordSale).toHaveBeenCalledTimes(1);
    const payload = recordSale.mock.calls[0]?.[0];
    expect(payload?.paidAmount).toBe(250);
    expect(payload?.dueAmount).toBe(0);
    expect(payload?.creditNoteAppliedAmount).toBe(50);
    expect(payload?.creditNoteRedemptions).toHaveLength(1);
    expect(service.paymentSplitError()).toBe('');
  });

  it('blocks submit when payment split ignores payable credit-note amount', async () => {
    const { service, recordSale } = buildService();

    service.appliedCreditNotes.set([
      {
        creditNoteId: 'cn-1',
        code: 'CN-001',
        availableBalance: 100,
        expiresAt: null,
        status: 'Active',
        amount: 50,
      },
    ]);

    service.paymentForm.controls.paidAmount.setValue(150);
    service.paymentForm.controls.dueAmount.setValue(150);

    await service.onSubmit();

    expect(service.paymentSplitError()).toBe('sales.newSale.invalidPaymentSplit');
    expect(recordSale).not.toHaveBeenCalled();
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('durable checkout intent', () => {
    function readyToSubmit(service: TestCartSubmitService): void {
      service.paymentForm.controls.paidAmount.setValue(300);
      service.paymentForm.controls.dueAmount.setValue(0);
    }

    it('requires live manager reason, exact quantity and a current same-zone preview before preparing checkout', async () => {
      const { service, recordSale, checkoutIntents, session, cart } = buildService();
      readyToSubmit(service);
      session.update(s => ({ ...s, shops: [{ shopId: 'shop-1', role: 'Manager' }] }));
      service.expiryBusinessTimeZone.set('Asia/Kolkata');
      const businessDate = new Intl.DateTimeFormat(
        'en-CA',
        { timeZone: 'Asia/Kolkata', year: 'numeric', month: '2-digit', day: '2-digit' }
      ).format(
        new Date()
      );
      service.checkoutPreview.update(p => ({ ...requiredValue(
        p
      ), expiryDecisions: [{ itemId: 'item-1', inventoryBatchId: 'batch-1', quantity: 1, batchVersion: 8,
        decision: { allowed: true, reasonCode: 'Expiry.Expired', warning: true, requiresApproval: true,
          policyVersion: 2, catalogVersion: 3, businessDate,
          physicalQuantity: 10, quarantinedQuantity: 0, availableQuantity: 10 } }] }));
      await service.onSubmit();
      expect(checkoutIntents.prepare).not.toHaveBeenCalled();
      service.onExpiryApprovalReason('Inspected');
      cart.update(rows => rows.map(x => ({ ...x, quantity: 2 })));
      await service.onSubmit();
      expect(checkoutIntents.prepare).not.toHaveBeenCalled();
      cart.update(rows => rows.map(x => ({ ...x, quantity: 1 })));
      service.onExpiryApprovalReason('Inspected');
      await service.onSubmit();
      expect(recordSale).toHaveBeenCalled();
      const frozen = checkoutIntents.prepare.mock.calls[0][1];
      expect(frozen.expiryApprovals).toEqual(
        [{ inventoryBatchId: 'batch-1', quantity: 1, batchVersion: 8, policyVersion: 2, catalogVersion: 3, reason: 'Inspected' }]
      );
      service.onExpiryApprovalReason('Changed after send');
      await service.onSubmit();
      expect(checkoutIntents.prepare).toHaveBeenCalledTimes(1);
      expect(frozen.expiryApprovals[0].reason).toBe('Inspected');
    });

    it('sends expectedTaxProfileRevision from checkout preview and blocks unreviewed GST lines', async () => {
      const { service, checkoutIntents, recordSale } = buildService();
      readyToSubmit(service);
      service.checkoutPreview.update((p) => ({
        ...requiredValue(p),
        taxProfileRevision: 4,
        lines: [{ ...(requiredValue(p).lines[0]), requiresSalesGstReview: true }],
      }));

      await service.onSubmit();
      expect(checkoutIntents.prepare).not.toHaveBeenCalled();
      expect(service.paymentSplitError()).toBe('errors.sales.gstReviewRequired');

      service.checkoutPreview.update((p) => ({
        ...requiredValue(p),
        taxProfileRevision: 4,
        lines: [{ ...(requiredValue(p).lines[0]), requiresSalesGstReview: false }],
      }));

      await service.onSubmit();
      expect(recordSale).toHaveBeenCalled();
      expect(checkoutIntents.prepare.mock.calls[0][1].expectedTaxProfileRevision).toBe(4);
    });

    it('persists the intent before sending and sends the stored request', async () => {
      const { service, recordSale, checkoutIntents } = buildService();
      readyToSubmit(service);
      recordSale.mockImplementation(() => {
        expect(checkoutIntents.prepare).toHaveBeenCalledTimes(1);
      });

      await service.onSubmit();

      expect(checkoutIntents.prepare).toHaveBeenCalledWith(
        { userId: 'user-1', shopId: 'shop-1' },
        expect.objectContaining({ idempotencyKey: 'test-key' }),
      );
      const intent = await checkoutIntents.prepare.mock.results[0].value;
      expect(recordSale).toHaveBeenCalledWith(intent.request, intent.intentId);
      expect(service.activeCheckoutIntentId()).toBe(intent.intentId);
    });

    it('sends nothing and keeps the cart editable when the intent cannot be stored', async () => {
      const { service, recordSale, checkoutIntents } = buildService();
      readyToSubmit(service);
      checkoutIntents.prepare.mockRejectedValueOnce(new Error('QuotaExceededError'));

      await service.onSubmit();

      expect(recordSale).not.toHaveBeenCalled();
      expect(service.activeCheckoutIntentId()).toBeNull();
      expect(service.paymentSplitError()).toBe('sales.newSale.pendingCheckout.persistFailed');
    });

    it('does not prepare a new checkout for an enforced denial', async () => {
      const { service, recordSale, checkoutIntents, licenceDenial } = buildService();
      readyToSubmit(service);
      licenceDenial.set('billing.status.tradingAuthority.pending');

      await service.onSubmit();

      expect(checkoutIntents.prepare).not.toHaveBeenCalled();
      expect(recordSale).not.toHaveBeenCalled();
    });

    it('blocks a replacement checkout while the cart checkout is unresolved', async () => {
      const { service, recordSale, checkoutIntents } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      service.paymentForm.controls.paidAmount.setValue(200);

      await service.onSubmit();

      expect(checkoutIntents.prepare).toHaveBeenCalledTimes(1);
      expect(recordSale).toHaveBeenCalledTimes(1);
      expect(service.paymentSplitError()).toBe('sales.newSale.pendingCheckout.blocksSubmit');
    });

    it('does not turn an unresolved online checkout into an offline invoice', async () => {
      const { service, recordSale } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      vi.spyOn(service, 'isOfflineMode').mockReturnValue(true);
      vi.spyOn(service, 'isOfflineEligible').mockReturnValue(true);

      await service.onSubmit();

      expect(service.offlineSubmitCalls).toBe(0);
      expect(recordSale).toHaveBeenCalledTimes(1);
      expect(service.paymentSplitError()).toBe('sales.newSale.pendingCheckout.blocksSubmit');
    });

    it('retries the original stored request while new online trading is blocked', async () => {
      const { service, recordSale, licenceDenial } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      await service.refreshPendingCheckouts();
      const [originalRequest, intentId] = recordSale.mock.calls[0];
      service.paymentForm.controls.paidAmount.setValue(10);
      licenceDenial.set('billing.status.tradingAuthority.expired');

      service.onRetryCheckout(intentId);

      expect(recordSale).toHaveBeenCalledTimes(2);
      expect(recordSale.mock.calls[1]).toEqual([originalRequest, intentId]);
    });

    it('rebinds a restored cart to its unresolved checkout after a reload', async () => {
      const { service, storedIntents } = buildService();
      storedIntents.set('intent-from-before-reload', {
        intentId: 'intent-from-before-reload',
        userId: 'user-1',
        shopId: 'shop-1',
        status: 'uncertain',
        createdAt: '2026-11-01T00:00:00.000Z',
        request: { items: [{ clientLineKey: 'line-1' }], paidAmount: 300, dueAmount: 0 },
      });

      await service.refreshPendingCheckouts();

      expect(service.activeCheckoutIntentId()).toBe('intent-from-before-reload');
      expect(service.pendingCheckouts()).toHaveLength(1);
    });

    it('does not bind or show checkouts from another shop', async () => {
      const { service, storedIntents } = buildService();
      storedIntents.set('other-shop', {
        intentId: 'other-shop',
        userId: 'user-1',
        shopId: 'shop-2',
        status: 'uncertain',
        createdAt: '2026-11-01T00:00:00.000Z',
        request: { items: [{ clientLineKey: 'line-1' }], paidAmount: 300, dueAmount: 0 },
      });

      await service.refreshPendingCheckouts();

      expect(service.activeCheckoutIntentId()).toBeNull();
      expect(service.pendingCheckouts()).toHaveLength(0);
    });

    it('frees the cart for editing once its checkout is definitively rejected', async () => {
      const { service, storedIntents } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      const intentId = requiredValue(service.activeCheckoutIntentId());
      requiredValue(storedIntents.get(intentId)).status = 'rejected';

      await service.refreshPendingCheckouts();

      expect(service.activeCheckoutIntentId()).toBeNull();
    });

    it('reconciles a checkout confirmed elsewhere instead of letting the cart submit again', async () => {
      const { service, storedIntents, checkoutIntents, checkoutRecovered } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      const intentId = requiredValue(service.activeCheckoutIntentId());
      requiredValue(storedIntents.get(intentId)).status = 'confirmed';
      const sale = { saleId: 'sale-1', invoiceNumber: 'INV-1' };
      checkoutIntents.recover.mockReturnValue(
        of({ kind: 'replayed', intent: storedIntents.get(intentId), sale }),
      );

      await service.refreshPendingCheckouts();

      expect(checkoutRecovered).toHaveBeenCalledWith(sale, intentId);
      expect(service.activeCheckoutIntentId()).toBe(intentId);
    });

    it('starting a new draft detaches the cart but keeps the checkout recoverable', async () => {
      const { service, checkoutIntents, cart } = buildService();
      readyToSubmit(service);
      await service.onSubmit();
      await service.refreshPendingCheckouts();
      vi.spyOn(service, 'resetTransientState').mockImplementation(() => cart.set([]));

      service.onStartNewDraft();
      await service.refreshPendingCheckouts();

      expect(service.activeCheckoutIntentId()).toBeNull();
      expect(service.pendingCheckouts()).toHaveLength(1);
      expect(checkoutIntents.prepare).toHaveBeenCalledTimes(1);
    });
  });
});
