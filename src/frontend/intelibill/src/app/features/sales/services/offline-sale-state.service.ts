import { ShopContextService } from '../../../core/context/shop-context.service';
import type { SellabilityDecision } from '../../expiry/services/expiry.models';
import { evaluateExpiry, shopBusinessDate } from '../../expiry/services/expiry-policy-evaluator';
import { hasOfflineExpiryAuthority, isValidShopZone } from '../utils/offline-sales-snapshot.schema';
import { TillContextService } from '../../tills/services/till-context.service';
import { Injectable, inject, signal } from '@angular/core';

import { AuthService } from '../../../core/auth/auth.service';
import {
  OfflineSalesDeviceSettings,
  OfflineSalesDeviceSettingsStorage,
} from '../../../core/storage/offline-sales-device-settings.storage';
import {
  OfflineCustomerLiteSnapshot,
  OfflineSalesSnapshotIndexedDbService,
  OfflineSellableBatchSnapshot,
  OfflineSellableServiceSnapshot,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { CartItem } from './sale-cart-state.service';
import { OfflineFinalizeRequest } from './offline-sale-finalization.service';
import { calculateOfflineFrozenSale } from './offline-sale-pricing-calculator';
import { OfflineIssuanceLock } from '../../../core/storage/offline-issuance-lock';
import { OfflineIssuanceAuthorityService, leasedSalesGstMode } from './offline-issuance-authority.service';
import { offlinePricingLine, offlineSaleSelections, readOfflineSaleCatalog, type OfflineSaleSelection } from './offline-sale-catalog';
import { projectOfflinePreview } from './offline-sale-preview';
import { OfflineSaleFinalizationService } from './offline-sale-finalization.service';
import { OfflineSalesQueueIndexedDbService } from './offline-sales-queue-indexeddb.service';
import { OfflineSalesQueueSyncService } from './offline-sales-queue-sync.service';
import { SalePreviewDto, ServiceCartLine } from './sale.models';
import { AvailableBatchDto } from '../../inventory/services/inventory.models';
import { invoiceErrorKey } from '../utils/invoice-error-keys';
import { InvoiceLeaseIndexedDbService } from '../../../core/storage/invoice-lease-indexeddb.service';

const permitRefusalKeys = {
  OFFLINE_PERMIT_INVALID: 'sales.newSale.offline.blockPermitInvalid',
  OFFLINE_PERMIT_EXPIRED: 'sales.newSale.offline.blockPermitExpired',
  OFFLINE_CLOCK_INCONSISTENT: 'sales.newSale.offline.blockClockInconsistent',
} as const;

const MAX_OFFLINE_AGE_MS = 48 * 60 * 60 * 1000;

/** Expired authority needs a catalog refresh even when its captured policy would allow the lot. */
function offlineSellability(
  decision: SellabilityDecision,
  evidenceExpiresAt: string,
): SellabilityDecision {
  if (Date.now() > Date.parse(evidenceExpiresAt)) {
    return {
      ...decision,
      allowed: false,
      availableQuantity: 0,
      reasonCode: 'Expiry.OfflineRefreshRequired',
      warning: false,
      requiresApproval: false,
    };
  }
  return decision.requiresApproval
    ? { ...decision, allowed: false, availableQuantity: 0 }
    : decision;
}

export interface OfflineSubmitRequest {
  readonly clientSaleId: string;
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly dueAmount: number;
  readonly totalAmount: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly selectedCustomerId: string | null;
  readonly saleDiscountType: 0 | 1 | 2;
  readonly saleDiscountValue: number;
  readonly lines: readonly OfflineSaleSelection[];
}

export interface OfflineSaleSubmitSuccess {
  readonly ok: true;
  readonly confirmation: {
    readonly invoiceNumber: string;
    readonly grandTotal: number;
    readonly clientSaleId: string;
  };
}

export interface OfflineSaleSubmitFailure {
  readonly ok: false;
  readonly errorKey: string;
  /** The verified signed instant offline permission ended at, when that is why the sale was refused. */
  readonly reconnectBy?: string;
}

export type OfflineSaleSubmitResult = OfflineSaleSubmitSuccess | OfflineSaleSubmitFailure;

export class OfflineSalePreviewError extends Error {}

interface OfflineSalePreviewContext {
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly saleDiscountType: 0 | 1 | 2;
  readonly saleDiscountValue: number;
}

@Injectable({ providedIn: 'root' })
export class OfflineSaleStateService {
  private readonly context = inject(ShopContextService);
  private readonly tillContext = inject(TillContextService);
  private readonly authService = inject(AuthService);
  private readonly deviceSettingsStorage = inject(OfflineSalesDeviceSettingsStorage);
  private readonly snapshotDb = inject(OfflineSalesSnapshotIndexedDbService);
  private readonly queueDb = inject(OfflineSalesQueueIndexedDbService);
  private readonly queueSync = inject(OfflineSalesQueueSyncService);
  private readonly offlineFinalization = inject(OfflineSaleFinalizationService);
  private readonly authority = inject(OfflineIssuanceAuthorityService);
  private readonly issuanceLock = inject(OfflineIssuanceLock);
  private readonly leaseDb = inject(InvoiceLeaseIndexedDbService);

  readonly offlineDeviceSettings = signal<OfflineSalesDeviceSettings | null>(null);

  readonly snapshotCompletedAt = signal<string | null>(null);
  readonly offlineCatalog = signal<readonly OfflineSellableBatchSnapshot[] | null>(null);
  readonly offlineServices = signal<readonly OfflineSellableServiceSnapshot[] | null>(null);
  readonly offlineCustomers = signal<readonly OfflineCustomerLiteSnapshot[]>([]);
  readonly offlinePendingCount = signal<number>(0);
  readonly offlineNeedsReviewCount = signal<number>(0);
  readonly offlineInvoiceRemaining = signal<number>(0);
  /**
   * The device's stored lease froze no seller profile (it was reserved before devices issued documents), so offline
   * sales will be refused until an owner or manager turns offline billing on again while online.
   */
  readonly offlineLeaseNeedsRenewal = signal(false);

  private readonly offlineCatalogCacheKey = signal<string | null>(null);

  async refreshSnapshot(): Promise<void> {
    const shopId = this.activeShopId;
    if (!shopId) {
      this.offlineDeviceSettings.set(null);
      this.snapshotCompletedAt.set(null);
      this.offlineCatalog.set(null);
      this.offlineServices.set(null);
      this.offlineCatalogCacheKey.set(null);
      this.offlineCustomers.set([]);
      this.offlinePendingCount.set(0);
      this.offlineNeedsReviewCount.set(0);
      this.offlineInvoiceRemaining.set(0);
      this.offlineLeaseNeedsRenewal.set(false);
      return;
    }

    const { isCurrent } = this.captureCheckout(shopId);
    if (!isCurrent()) return;
    const settings = this.deviceSettingsStorage.loadSettings(shopId);
    this.offlineDeviceSettings.set(settings);
    this.offlineCatalog.set(null);
    this.offlineServices.set(null);
    this.offlineCatalogCacheKey.set(null);
    this.snapshotCompletedAt.set(null);
    this.offlineCustomers.set([]);
    this.offlinePendingCount.set(0);
    this.offlineNeedsReviewCount.set(0);
    this.offlineInvoiceRemaining.set(settings?.lastReservedLease?.remainingCount ?? 0);
    this.offlineLeaseNeedsRenewal.set(false);

    if (!settings?.enabled || !settings.deviceId) {
      return;
    }

    if (settings.lastReservedLease) {
      try {
        const lease = await this.leaseDb.loadLease(
          shopId,
          settings.deviceId,
          settings.lastReservedLease.fiscalYear,
        );
        if (!isCurrent()) return;
        this.offlineLeaseNeedsRenewal.set(!!lease && !lease.sellerProfile);
      } catch {
        // non-fatal: finalization refuses such a lease on its own
      }
    }

    const snapshotInfo = await this.snapshotDb.getUsableSnapshotInfo(shopId);
    if (!isCurrent()) return;
    this.snapshotCompletedAt.set(snapshotInfo?.completedAt ?? null);

    try {
      const customers = await this.snapshotDb.getUsableCustomers(shopId);
      if (!isCurrent()) return;
      this.offlineCustomers.set(customers);
    } catch {
      // non-fatal
    }

    try {
      const visible = await this.queueSync.refreshActiveStatusCounts();
      if (!isCurrent()) return;
      this.offlinePendingCount.set(visible.pending + visible.syncing);
      this.offlineNeedsReviewCount.set(visible.needsReview);
    } catch {
      // non-fatal
    }
  }

  async searchOfflineCatalog(term: string): Promise<readonly AvailableBatchDto[]> {
    const shopId = this.activeShopId;
    const q = term.trim().toLowerCase();
    const metadata = shopId ? await this.snapshotDb.getUsableSnapshotInfo(shopId) : null;
    if (metadata?.schemaVersion !== 4 || !isValidShopZone(metadata.businessTimeZoneId) || !metadata.catalogVersion) throw new Error('expiry.offline.refresh');
    const businessDate = shopBusinessDate(Date.now(), metadata.businessTimeZoneId);
    const cacheKey = `${shopId}:${this.snapshotCompletedAt() ?? ''}`;

    let catalog = this.offlineCatalog();
    if (!shopId) {
      this.offlineCatalog.set(null);
      this.offlineServices.set(null);
      this.offlineCatalogCacheKey.set(null);
      return [];
    }

    if (!catalog || this.offlineCatalogCacheKey() !== cacheKey) {
      [catalog] = await Promise.all([
        this.snapshotDb.getUsableBatches(shopId),
        this.snapshotDb.getUsableServices(shopId).then((svcs) => this.offlineServices.set(svcs)),
      ]);
      this.offlineCatalog.set(catalog);
      this.offlineCatalogCacheKey.set(cacheKey);
    }

    const services = this.offlineServices() ?? [];

    const matchedBatches = catalog.filter(
      (b) => b.itemName.toLowerCase().includes(q) || b.barcode.toLowerCase().startsWith(q),
    );
    const matchedServices = services.filter(
      (s) => s.name.toLowerCase().includes(q) || (s.code ?? '').toLowerCase().startsWith(q),
    );

    const batchResults: AvailableBatchDto[] = matchedBatches.filter(b => hasOfflineExpiryAuthority(b, metadata.catalogVersion!)).map((b) => {
      const decision = evaluateExpiry({ batchId: b.batchId, itemId: b.itemId, expiryDate: b.expiryDate, manufacturingDate: b.manufacturingDate,
        physicalQuantity: b.physicalQuantity!, quarantinedQuantity: b.quarantinedQuantity!, batchVersion: b.batchVersion!, itemActive: true, isVoided: false }, b.effectivePolicy!, metadata.catalogVersion!, businessDate);
      const sellability = offlineSellability(decision, b.expiryEvidenceExpiresAt!);
      return {
      sellability, availableQuantity: sellability.availableQuantity, quarantinedQuantity: b.quarantinedQuantity, version: b.batchVersion,
      barcode: b.barcode,
      itemName: b.itemName,
      batchNumber: b.batchNumber,
      inventoryBatchId: b.batchId,
      quantity: b.physicalQuantity!,
      costPrice: b.costPrice,
      salesPrice: b.salesPrice,
      mrp: b.mrp,
      taxRatePercent: b.taxRatePercent,
      taxIncluded: b.taxIncluded,
      purchaseTaxIncluded: b.purchaseTaxIncluded,
      hsnCode: b.hsnCode ?? null,
      expiryDate: b.expiryDate ?? null,
      lineType: 'goods',
      uom: b.uom ?? '',
      // A snapshot taken before units carries no precision: whole units, printed NOS, until it is refreshed.
      quantityScale: b.quantityScale ?? 0,
      documentUnit: b.documentUnit ?? 'NOS',
    }; });

    const serviceResults: AvailableBatchDto[] = matchedServices.map((s) => ({
      barcode: s.code ?? s.serviceId,
      itemName: s.name,
      batchNumber: '',
      inventoryBatchId: s.serviceId,
      quantity: Number.MAX_SAFE_INTEGER,
      costPrice: 0,
      salesPrice: s.price,
      mrp: 0,
      taxRatePercent: s.taxRatePercent,
      taxIncluded: s.taxIncluded,
      hsnCode: s.hsnCode ?? null,
      expiryDate: null,
      lineType: 'service',
      serviceId: s.serviceId,
    }));

    return [...batchResults, ...serviceResults];
  }

  async buildOfflinePreview(
    cart: readonly CartItem[],
    context: OfflineSalePreviewContext,
    services: readonly ServiceCartLine[] = [],
  ): Promise<SalePreviewDto> {
    const shopId = this.activeShopId;
    const invocation = this.authority.capture(shopId);
    if (!invocation) throw new OfflineSalePreviewError('sales.newSale.offline.blockPermitInvalid');

    const result = await this.issuanceLock.runExclusive(shopId, async () => {
      const settings = this.deviceSettingsStorage.loadSettings(shopId);
      const lease = settings?.lastReservedLease;
      if (!settings?.enabled || !settings.deviceId || !lease) {
        throw new OfflineSalePreviewError('sales.newSale.offline.blockInvoiceUnavailable');
      }
      const metadata = await this.snapshotDb.getUsableSnapshotInfo(shopId);
      const now = Date.now();
      if (!metadata || !(now - Date.parse(metadata.completedAt) <= MAX_OFFLINE_AGE_MS)) {
        throw new OfflineSalePreviewError('sales.newSale.offline.blockSnapshotTooOld');
      }
      const { businessTimeZoneId, catalogVersion } = metadata;
      if (metadata.schemaVersion !== 4 || !isValidShopZone(businessTimeZoneId) || !catalogVersion) {
        throw new OfflineSalePreviewError('expiry.offline.refresh');
      }
      const soldAt = new Date(now).toISOString();
      const permission = await this.authority.authorize(invocation, {
        shopId,
        deviceId: settings.deviceId,
        fiscalYear: lease.fiscalYear,
        soldAt,
        snapshotId: metadata.snapshotId,
        snapshotCompletedAt: metadata.completedAt,
        tillSessionId: this.tillContext.enabled() ? this.tillContext.selected()?.id ?? null : null,
      });
      if (!permission.ok) throw new OfflineSalePreviewError(permitRefusalKeys[permission.reason]);
      if (permission.lease.nextNumber > permission.lease.rangeEnd) {
        throw new OfflineSalePreviewError('sales.newSale.offline.blockInvoiceUnavailable');
      }
      const mode = leasedSalesGstMode(permission.lease);
      if (!mode) throw new OfflineSalePreviewError('sales.newSale.offline.blockSellerProfileUnavailable');

      const catalog = await readOfflineSaleCatalog(this.snapshotDb, shopId);
      const lines = offlineSaleSelections(cart, services).map(selection => {
        const line = offlinePricingLine(selection, catalog);
        if (!line) throw new OfflineSalePreviewError('sales.newSale.offline.blockMissingItem');
        return line;
      });
      const expiryDecisions = cart.map(line => previewExpiry(
        line, catalog.batches.get(line.inventoryBatchId), catalogVersion, shopBusinessDate(now, businessTimeZoneId),
      ));
      const pricing = calculateOfflineFrozenSale({
        ...context,
        soldAt,
        saleDiscount: { type: context.saleDiscountType, value: context.saleDiscountValue },
        lines,
        rules: catalog.rules,
      }, mode);
      const current = await this.snapshotDb.getUsableSnapshotInfo(shopId);
      if (current?.snapshotId !== metadata.snapshotId) throw new OfflineSalePreviewError('expiry.offline.refresh');
      const refusal = this.authority.refusalNow(invocation, permission, soldAt);
      if (refusal) throw new OfflineSalePreviewError(permitRefusalKeys[refusal.reason]);
      return projectOfflinePreview(pricing, expiryDecisions, mode);
    });
    if (!result.acquired) throw new OfflineSalePreviewError('sales.newSale.offline.blockInvoiceUnavailable');
    return result.value;
  }

  async findIssuedCheckout(clientSaleId: string): Promise<OfflineSaleSubmitSuccess['confirmation'] | null> {
    const shopId = this.activeShopId;
    const userId = this.authService.session()?.user?.id;
    const { isCurrent } = this.captureCheckout(shopId);
    if (!shopId || !userId || !isCurrent()) return null;
    const deviceId = this.deviceSettingsStorage.loadSettings(shopId)?.deviceId;
    if (!deviceId) return null;

    const queued = await this.queueDb.getQueuedSale(shopId, deviceId, clientSaleId);
    if (!isCurrent() || queued?.payload.issuedByUserId !== userId) return null;
    return {
      invoiceNumber: queued.payload.invoiceNumber,
      grandTotal: queued.payload.pricing.totals.grandTotal,
      clientSaleId: queued.payload.clientSaleId,
    };
  }

  async submitOfflineSale(payload: OfflineSubmitRequest): Promise<OfflineSaleSubmitResult> {
    const shopId = this.activeShopId;
    if (!shopId) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockDeviceNotEnabled' };
    }

    const { expectedEpoch, expectedSessionId, isCurrent } = this.captureCheckout(shopId);
    const detached = { ok: false, errorKey: 'sales.newSale.offline.blockPermitInvalid' } as const;
    if (!isCurrent()) return detached;

    // Another tab or the reconnect cycle may have adopted a new fiscal lease since this till opened.
    const settings = this.deviceSettingsStorage.loadSettings(shopId);
    this.offlineDeviceSettings.set(settings);
    if (!settings?.enabled || !settings.deviceId) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockDeviceNotEnabled' };
    }

    let tillEvidence;
    try {
      tillEvidence = await this.tillContext.offlineEvidence(
        payload.paymentMethod,
        payload.paidAmount,
      );
    } catch {
      return { ok: false, errorKey: 'tills.sessionRequired' } as const;
    }
    if (!isCurrent()) return detached;
    const snapshotCompletedAt = await this.resolveOfflineSnapshotCompletedAt(shopId, isCurrent);
    if (!isCurrent()) return detached;
    if (!snapshotCompletedAt) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockSnapshotStale' };
    }

    const snapshotAgeMs = Date.now() - Date.parse(snapshotCompletedAt);
    if (!Number.isFinite(snapshotAgeMs)) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockSnapshotStale' };
    }
    if (snapshotAgeMs > MAX_OFFLINE_AGE_MS) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockSnapshotTooOld' };
    }

    const lease = this.acquireInvoiceLease();
    if (!lease) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockInvoiceUnavailable' };
    }

    const hasGrace = await this.authService.canUseOfflineSalesAuthGrace();
    if (!isCurrent()) return detached;
    if (!hasGrace) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockAuthGraceInvalid' };
    }

    if (
      !Number.isFinite(payload.paidAmount) ||
      !Number.isFinite(payload.dueAmount) ||
      payload.paidAmount < 0 ||
      payload.dueAmount < 0 ||
      !this.areAmountsEqual(payload.paidAmount + payload.dueAmount, payload.totalAmount)
    ) {
      return { ok: false, errorKey: 'sales.newSale.invalidPaymentSplit' };
    }

    const offlineCustomer = await this.resolveOfflineCustomer(shopId, payload.selectedCustomerId, isCurrent);
    if (!isCurrent()) return detached;
    if ((payload.paymentMethod === 4 || payload.dueAmount > 0) && !offlineCustomer) {
      return { ok: false, errorKey: 'sales.newSale.offline.blockDueRequiresCustomer' };
    }

    const pricingInput: OfflineFinalizeRequest['pricingInput'] = {
      soldAt: new Date().toISOString(),
      paymentMethod: payload.paymentMethod,
      paidAmount: payload.paidAmount,
      customerId: offlineCustomer?.customerId ?? payload.customerId,
      customerName: offlineCustomer?.name ?? payload.customerName,
      customerPhone: offlineCustomer?.phoneNumber ?? payload.customerPhone,
      saleDiscount: {
        type: payload.saleDiscountType as 0 | 1 | 2,
        value: payload.saleDiscountValue,
      },
      lines: payload.lines,
    };

    const request: OfflineFinalizeRequest = {
      clientSaleId: payload.clientSaleId,
      quotedTotal: payload.totalAmount,
      expectedEpoch,
      expectedSessionId,
      shopId,
      deviceId: settings.deviceId,
      fiscalYear: lease.fiscalYear,
      pricingInput,
      tillEvidence,
      maxSnapshotAgeMs: MAX_OFFLINE_AGE_MS,
    };

    const result = await this.offlineFinalization.finalizeAndQueue(request);
    if (!result.ok) {
      if (!isCurrent()) return detached;
      const reasonKey: Record<typeof result.reason, string> = {
        ...permitRefusalKeys,
        TILL_CONTEXT_INVALID: 'tills.sessionRequired',
        BELOW_RECORDED_COST: 'sales.newSale.offline.blockBelowRecordedCost',
        EXPIRY_REFRESH_REQUIRED: 'expiry.offline.refresh',
        EXPIRY_BLOCKED: 'expiry.offline.blocked',
        EXPIRY_ONLINE_APPROVAL_REQUIRED: 'expiry.offline.onlineApproval',
        SNAPSHOT_STALE: 'sales.newSale.offline.blockSnapshotStale',
        MISSING_CATALOG_ITEM: 'sales.newSale.offline.blockMissingItem',
        INSUFFICIENT_SHADOW_STOCK: 'sales.newSale.offline.blockInsufficientStock',
        MISSING_DUE_CUSTOMER: 'sales.newSale.offline.blockDueRequiresCustomer',
        INVOICE_UNAVAILABLE: 'sales.newSale.offline.blockInvoiceUnavailable',
        SERVICES_NOT_SUPPORTED: 'sales.newSale.offline.servicesNotSupported',
        PAYMENT_TOTAL_CHANGED: 'sales.newSale.invalidPaymentSplit',
        INVALID_AMOUNT: 'sales.newSale.offline.blockInvalidAmount',
        SELLER_PROFILE_UNAVAILABLE: 'sales.newSale.offline.blockSellerProfileUnavailable',
        DOCUMENT_UNAVAILABLE: 'sales.newSale.offline.blockDocumentUnavailable',
        CUSTOMER_UNAVAILABLE: 'sales.newSale.offline.blockCustomerUnavailable',
        QUANTITY_PRECISION_EXCEEDED: 'sales.newSale.offline.blockQuantityPrecision',
        GST_REVIEW_REQUIRED: 'errors.sales.gstReviewRequired',
        GST_SNAPSHOT_REFRESH_REQUIRED: 'sales.newSale.offline.blockGstSnapshotRefresh',
      };

      return {
        ok: false,
        errorKey:
          (result.reason === 'DOCUMENT_UNAVAILABLE' ? invoiceErrorKey(result.errorCode) : null) ??
          reasonKey[result.reason],
        ...(result.reconnectBy ? { reconnectBy: result.reconnectBy } : {}),
      };
    }

    const issuedLeaseId = result.payload.licenceEvidence?.leaseId ?? lease.leaseId;
    const updated = this.deviceSettingsStorage.updateSettings(settings.shopId, current =>
      current.deviceId === settings.deviceId && current.lastReservedLease?.leaseId === issuedLeaseId
        ? { ...current, lastReservedLease: { ...current.lastReservedLease, remainingCount: result.remainingInvoiceCount } }
        : current,
    );
    if (!isCurrent()) return detached;
    if (updated) this.offlineDeviceSettings.set(updated);
    this.offlineInvoiceRemaining.set(updated?.lastReservedLease?.remainingCount ?? result.remainingInvoiceCount);

    return {
      ok: true,
      confirmation: {
        invoiceNumber: result.payload.invoiceNumber,
        grandTotal: result.payload.pricing.totals.grandTotal,
        clientSaleId: result.payload.clientSaleId,
      },
    };
  }

  acquireInvoiceLease(): OfflineSalesDeviceSettings['lastReservedLease'] | null {
    const settings = this.offlineDeviceSettings();
    if (!settings?.enabled || !settings.lastReservedLease || !settings.deviceId) {
      return null;
    }

    const lease = settings.lastReservedLease;
    if (lease.remainingCount <= 0) {
      return null;
    }

    const expiresAtMs = Date.parse(lease.expiresAt);
    return Number.isFinite(expiresAtMs) && expiresAtMs > Date.now() ? lease : null;
  }

  private get activeShopId(): string {
    return this.authService.session()?.activeShopId ?? '';
  }

  private captureCheckout(shopId: string) {
    const scope = this.context.scope();
    const expectedEpoch = this.context.epoch();
    const session = this.authService.session();
    const userId = session?.user?.id;
    const expectedSessionId = session?.sessionId ?? null;
    const isCurrent = () => {
      const active = this.authService.session();
      return (
        this.context.epoch() === expectedEpoch && this.context.scope() === scope &&
        (!scope || (scope.shopId === shopId && scope.userId === userId)) &&
        !this.context.dataRestricted() && active?.activeShopId === shopId &&
        active.user?.id === userId && (active.sessionId ?? null) === expectedSessionId
      );
    };
    return { expectedEpoch, expectedSessionId, isCurrent };
  }

  private async resolveOfflineSnapshotCompletedAt(shopId: string, isCurrent: () => boolean): Promise<string | null> {
    const snapshotInfo = await this.snapshotDb.getUsableSnapshotInfo(shopId);
    const completedAt = snapshotInfo?.completedAt ?? null;
    if (isCurrent()) this.snapshotCompletedAt.set(completedAt);
    return completedAt;
  }

  private async resolveOfflineCustomer(
    shopId: string,
    selectedCustomerId: string | null,
    isCurrent: () => boolean,
  ): Promise<OfflineCustomerLiteSnapshot | null> {
    if (!selectedCustomerId) {
      return null;
    }

    let customers = this.offlineCustomers();
    if (customers.length === 0) {
      customers = await this.snapshotDb.getUsableCustomers(shopId);
      if (isCurrent()) this.offlineCustomers.set(customers);
    }

    return customers.find((customer) => customer.customerId === selectedCustomerId) ?? null;
  }

  private roundAmount(value: number): number {
    return Number(value.toFixed(2));
  }

  private areAmountsEqual(left: number, right: number): boolean {
    return this.roundAmount(left) === this.roundAmount(right);
  }
}

function previewExpiry(
  line: CartItem,
  batch: OfflineSellableBatchSnapshot | undefined,
  catalogVersion: number,
  businessDate: string,
) {
  if (!batch || !hasOfflineExpiryAuthority(batch, catalogVersion)) throw new OfflineSalePreviewError('expiry.offline.refresh');
  const decision = evaluateExpiry({
    batchId: batch.batchId,
    itemId: batch.itemId,
    expiryDate: batch.expiryDate,
    manufacturingDate: batch.manufacturingDate,
    physicalQuantity: batch.physicalQuantity!,
    quarantinedQuantity: batch.quarantinedQuantity!,
    batchVersion: batch.batchVersion!,
    itemActive: true,
    isVoided: false,
  }, batch.effectivePolicy!, catalogVersion, businessDate);
  return {
    itemId: batch.itemId,
    inventoryBatchId: batch.batchId,
    quantity: line.quantity,
    batchVersion: batch.batchVersion!,
    decision: offlineSellability(decision, batch.expiryEvidenceExpiresAt!),
  };
}
