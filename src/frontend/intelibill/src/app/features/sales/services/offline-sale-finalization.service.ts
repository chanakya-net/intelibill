import { isValidShopZone } from '../utils/offline-sales-snapshot.schema';
import { Injectable, inject } from '@angular/core';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { InvoiceLeaseIndexedDbService, type InvoiceNumberClaim } from '../../../core/storage/invoice-lease-indexeddb.service';
import { OfflineIssuanceLock } from '../../../core/storage/offline-issuance-lock';
import {
  OfflineIssuanceAuthorityService,
  leasedSalesGstMode,
  type OfflineIssuanceGrant,
  type OfflineIssuanceInvocation,
  type OfflineIssuanceQuestion,
  type OfflineIssuanceRefusal,
} from './offline-issuance-authority.service';
import {
  OfflineSalesSnapshotIndexedDbService,
  type OfflineSellableBatchSnapshot,
  type OfflineUsableSnapshotInfo,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { buildOfflineInvoiceDocument, fiscalYearStartOf, type OfflineInvoiceDocumentDraft } from './offline-invoice-document.builder';
import { evaluateOfflineSaleEconomics } from './offline-sale-economics';
import { readOfflineSaleCatalog } from './offline-sale-catalog';
import { prepareInventory, pricePreparedSale } from './offline-sale-preparation';
import type { FinalizeFailure, OfflineFinalizeRequest, OfflineFinalizeResult } from './offline-sale-finalization.types';
export type { OfflineFinalizeRequest, OfflineFinalizeResult } from './offline-sale-finalization.types';
import { MONEY_SCALE, toScaled } from './offline-money.math';
import type { OfflineFrozenSalePricing, OfflineQueuedSalePayload } from './offline-sale-core.types';
import { OfflineQueueWriteRefusedError, OfflineSalesQueueIndexedDbService } from './offline-sales-queue-indexeddb.service';
import { OfflineSalesShadowStockIndexedDbService } from './offline-sales-shadow-stock-indexeddb.service';

interface IssuanceContext {
  readonly invocation: OfflineIssuanceInvocation;
  readonly permission: OfflineIssuanceGrant;
  readonly question: OfflineIssuanceQuestion;
  readonly detached: AbortSignal;
}

interface OfflinePreparedSale {
  readonly ok: true;
  readonly pricing: OfflineFrozenSalePricing;
  readonly document: OfflineInvoiceDocumentDraft;
  readonly batches: ReadonlyMap<string, OfflineSellableBatchSnapshot>;
  readonly requestedByBatch: ReadonlyMap<string, number>;
}

@Injectable({ providedIn: 'root' })
export class OfflineSaleFinalizationService {
  private readonly auth = inject(AuthService);
  private readonly snapshotDb = inject(OfflineSalesSnapshotIndexedDbService);
  private readonly leaseDb = inject(InvoiceLeaseIndexedDbService);
  private readonly queueDb = inject(OfflineSalesQueueIndexedDbService);
  private readonly shadowDb = inject(OfflineSalesShadowStockIndexedDbService);
  private readonly authority = inject(OfflineIssuanceAuthorityService);
  private readonly issuanceLock = inject(OfflineIssuanceLock);
  private readonly context = inject(ShopContextService);

  /**
   * Issues one offline invoice. The whole decision runs alone on this device for the shop (one exclusive lock), and
   * the stored permission is verified twice: before a number is taken and again before the queue row is written.
   */
  async finalizeAndQueue(request: OfflineFinalizeRequest): Promise<OfflineFinalizeResult> {
    // Captured before the first await: a scope that changes later is never mistaken for the one that asked.
    const invocation = this.authority.capture(request.shopId);
    const detach = new AbortController();
    const unregister = this.context.onDetach(() => detach.abort());
    try {
      const outcome = await this.issuanceLock.runExclusive(request.shopId, () =>
        this.finalizeExclusive(request, invocation, detach.signal),
      );
      // Without safe serialization two tabs could take one number; nothing is issued, other offline features go on.
      return outcome.acquired ? outcome.value : { ok: false, reason: 'INVOICE_UNAVAILABLE' };
    } finally {
      unregister();
    }
  }

  // eslint-disable-next-line complexity -- Preserve issue, replay and refusal order under the issuance lock.
  private async finalizeExclusive(
    request: OfflineFinalizeRequest,
    invocation: OfflineIssuanceInvocation | null,
    detached: AbortSignal,
  ): Promise<OfflineFinalizeResult> {
    const owner = this.auth.session();
    const frozenTill = structuredClone(request.tillEvidence ?? {});
    if (Object.keys(frozenTill).length > 0 &&
      (!frozenTill.till || !frozenTill.tenderLines || !frozenTill.tillBusinessDate ||
        !owner?.user.id || frozenTill.tillCashierId !== owner.user.id || owner.activeShopId !== request.shopId)) {
      return { ok: false, reason: 'TILL_CONTEXT_INVALID' };
    }
    if (!owner?.user.id || owner.activeShopId !== request.shopId) return { ok: false, reason: 'EXPIRY_REFRESH_REQUIRED' };
    if (
      !invocation || detached.aborted || !this.authority.isCurrent(invocation) ||
      (request.expectedEpoch !== undefined && request.expectedEpoch !== invocation.epoch) ||
      (request.expectedSessionId !== undefined && request.expectedSessionId !== invocation.sessionId)
    ) {
      return { ok: false, reason: 'OFFLINE_PERMIT_INVALID' };
    }

    const { shopId, deviceId, fiscalYear, clientSaleId } = request;
    let queued;
    try {
      queued = await this.queueDb.getQueuedSale(shopId, deviceId, clientSaleId);
    } catch {
      return { ok: false, reason: 'INVOICE_UNAVAILABLE' };
    }
    if (detached.aborted || !this.authority.isCurrent(invocation)) return { ok: false, reason: 'OFFLINE_PERMIT_INVALID' };
    if (queued) {
      if (queued.payload.issuedByUserId !== invocation.userId) return { ok: false, reason: 'OFFLINE_PERMIT_INVALID' };
      const lease = await this.leaseDb.loadLease(shopId, deviceId, fiscalYear);
      if (!this.authority.isCurrent(invocation)) return { ok: false, reason: 'OFFLINE_PERMIT_INVALID' };
      return { ok: true, payload: queued.payload, remainingInvoiceCount: lease?.remainingCount ?? 0 };
    }

    const snapshot = await this.snapshotDb.getUsableSnapshotInfo(shopId);
    if (!snapshot?.completedAt) return { ok: false, reason: 'SNAPSHOT_STALE' };

    const snapshotAgeMs = Date.now() - Date.parse(snapshot.completedAt);
    if (Number.isNaN(snapshotAgeMs) || snapshotAgeMs > request.maxSnapshotAgeMs) {
      return { ok: false, reason: 'SNAPSHOT_STALE' };
    }

    if (snapshot.schemaVersion !== 4 || !isValidShopZone(snapshot.businessTimeZoneId) || !snapshot.catalogVersion)
      return { ok: false, reason: 'EXPIRY_REFRESH_REQUIRED' };
    // First guard: the stored permit, its signature, this owner and the clocks, before any number is taken.
    const question: OfflineIssuanceQuestion = {
      shopId: request.shopId,
      deviceId: request.deviceId,
      fiscalYear: request.fiscalYear,
      soldAt: request.pricingInput.soldAt,
      snapshotId: snapshot.snapshotId,
      snapshotCompletedAt: snapshot.completedAt,
      tillSessionId: frozenTill.till?.sessionId ?? null,
    };
    if (!(await this.settleInterruptedClaim(request))) return { ok: false, reason: 'INVOICE_UNAVAILABLE' };
    const permission = await this.authority.authorize(invocation, question);
    if (!permission.ok) return this.permissionRefusal(permission);

    const prepared = await this.prepareSale(request, permission, snapshot);
    if (!prepared.ok) return prepared;

    return this.commitPreparedSale(request, { invocation, permission, question, detached }, prepared, frozenTill);
  }

  private async commitPreparedSale(
    request: OfflineFinalizeRequest,
    issuance: IssuanceContext,
    prepared: OfflinePreparedSale,
    frozenTill: NonNullable<OfflineFinalizeRequest['tillEvidence']>,
  ): Promise<OfflineFinalizeResult> {
    const { invocation, permission, question, detached } = issuance;
    const { shopId, deviceId, fiscalYear, clientSaleId } = request;
    const { pricingInput } = request;
    const refusal = this.authority.refusalNow(invocation, permission, question.soldAt);
    if (detached.aborted) return { ok: false, reason: 'OFFLINE_PERMIT_INVALID' };
    if (refusal) return this.permissionRefusal(refusal);

    const claim = { leaseId: permission.lease.leaseId, number: permission.lease.nextNumber, clientSaleId };
    let consumed: Awaited<ReturnType<InvoiceLeaseIndexedDbService['consumeNextInvoiceNumber']>>;
    try {
      consumed = await this.leaseDb.consumeNextInvoiceNumber(shopId, deviceId, fiscalYear, {
        leaseId: claim.leaseId,
        nextNumber: claim.number,
        signedPermit: permission.signedPermit,
        clientSaleId,
      });
    } catch {
      return { ok: false, reason: 'INVOICE_UNAVAILABLE' };
    }
    const { invoiceNumber, remainingCount } = consumed;
    const consumedLeaseNextNumber = consumed.lease.nextNumber;
    const idempotencyKey = `offline-sale-${clientSaleId}`;

    const payload: OfflineQueuedSalePayload = {
      ...frozenTill,
      clientSaleId,
      idempotencyKey,
      shopId,
      deviceId,
      invoiceNumber,
      soldAt: pricingInput.soldAt,
      pricing: prepared.pricing,
      paymentMethod: pricingInput.paymentMethod,
      customerId: pricingInput.customerId,
      customerName: pricingInput.customerName,
      customerPhone: pricingInput.customerPhone,
      issuedByUserId: invocation.userId,
      document: { ...prepared.document, number: invoiceNumber },
      ...(prepared.document.documentType === 'Receipt' ? { syncReceipt: true } : {}),
      licenceEvidence: permission.evidence,
    };

    const saved = await this.saveIssuedSale(request, issuance, payload, claim, consumedLeaseNextNumber);
    if (saved) return saved;

    // Once queued, this checkout always replays the row. A shadow write can never cause a second issue.
    await this.updateShadowStock(request, prepared);
    return { ok: true, payload, remainingInvoiceCount: remainingCount };
  }

  private async saveIssuedSale(
    request: OfflineFinalizeRequest,
    issuance: IssuanceContext,
    payload: OfflineQueuedSalePayload,
    claim: InvoiceNumberClaim,
    consumedLeaseNextNumber: number,
  ): Promise<FinalizeFailure | null> {
    const { invocation, permission, question, detached } = issuance;
    // Second guard: everything is read and verified again, against the very lease the number came from.
    const current = await this.snapshotDb.getUsableSnapshotInfo(request.shopId);
    const recheck =
      current?.snapshotId === question.snapshotId && !detached.aborted
        ? await this.authority.authorize(invocation, {
            ...question,
            expected: {
              leaseId: claim.leaseId,
              signedPermit: permission.signedPermit,
              nextNumber: consumedLeaseNextNumber,
            },
          })
        : ({ ok: false, reason: 'OFFLINE_PERMIT_INVALID' } as const);
    if (!recheck.ok) {
      await this.releaseInvoiceNumber(request, consumedLeaseNextNumber, claim);
      return this.permissionRefusal(recheck);
    }

    let queueRefusal: ReturnType<OfflineIssuanceAuthorityService['refusalNow']> = null;
    try {
      await this.queueDb.savePendingSale(
        {
          shopId: request.shopId,
          deviceId: request.deviceId,
          clientSaleId: payload.clientSaleId,
          idempotencyKey: payload.idempotencyKey,
          invoiceNumber: payload.invoiceNumber,
          soldAt: payload.soldAt,
          payload,
        },
        {
          // Synchronous, inside the queue write: owner, session and signed window, with no await before the insert.
          stillAllowed: () => {
            queueRefusal = this.authority.refusalNow(invocation, recheck, question.soldAt);
            return queueRefusal === null;
          },
          signal: detached,
        },
      );
    } catch (error) {
      await this.releaseInvoiceNumber(request, consumedLeaseNextNumber, claim);
      if (error instanceof OfflineQueueWriteRefusedError) {
        return this.permissionRefusal(queueRefusal ?? { reason: 'OFFLINE_PERMIT_INVALID' });
      }
      throw error;
    }

    // The number is issued once the row is durable, even if the claim cannot be cleared now.
    await this.leaseDb.settleClaim(request.shopId, request.deviceId, request.fiscalYear, claim.clientSaleId).catch(() => undefined);
    return null;
  }

  private async updateShadowStock(request: OfflineFinalizeRequest, prepared: OfflinePreparedSale): Promise<void> {
    for (const batchId of prepared.requestedByBatch.keys()) {
      const batch = prepared.batches.get(batchId);
      if (!batch || batch.availableQuantity == null) continue;
      await this.shadowDb.ensureQuantity(request.shopId, request.deviceId, batchId, batch.availableQuantity);
    }
    for (const line of prepared.pricing.lines) {
      if (line.lineType === 'service') continue;
      await this.shadowDb.reduceQuantity(request.shopId, request.deviceId, line.inventoryBatchId, line.quantity);
    }
  }

  // eslint-disable-next-line complexity -- Keep inventory and pricing refusals in the same order.
  private async prepareSale(
    request: OfflineFinalizeRequest,
    permission: OfflineIssuanceGrant,
    snapshot: OfflineUsableSnapshotInfo,
  ): Promise<OfflinePreparedSale | FinalizeFailure> {
    const { pricingInput, shopId } = request;
    const sellerProfile = permission.lease.sellerProfile;
    const mode = leasedSalesGstMode(permission.lease);
    const fiscalYearStart = fiscalYearStartOf(permission.lease.fiscalYear);
    if (!sellerProfile || !mode || fiscalYearStart === null) return { ok: false, reason: 'SELLER_PROFILE_UNAVAILABLE' };

    if (mode !== 'NoGst' && pricingInput.lines.some((line) => line.lineType === 'service')) {
      return { ok: false, reason: 'SERVICES_NOT_SUPPORTED' };
    }

    const catalog = await readOfflineSaleCatalog(this.snapshotDb, shopId);
    const inventory = await prepareInventory(request, snapshot, catalog, this.shadowDb);
    if (!inventory.ok) return inventory;

    let pricing: OfflineFrozenSalePricing;
    try {
      pricing = pricePreparedSale(pricingInput, catalog, inventory.expiryProofs, mode);
      if (mode === 'NoGst' && (
        toScaled(request.quotedTotal, MONEY_SCALE) !== toScaled(pricing.totals.grandTotal, MONEY_SCALE) ||
        pricing.totals.paidAmount > pricing.totals.grandTotal
      )) {
        return { ok: false, reason: 'PAYMENT_TOTAL_CHANGED' };
      }
    } catch (error) {
      if (error instanceof RangeError) return { ok: false, reason: 'INVALID_AMOUNT' };
      throw error;
    }
    if (evaluateOfflineSaleEconomics(pricing).belowCostLineIds.length > 0) return { ok: false, reason: 'BELOW_RECORDED_COST' };

    const customer = pricingInput.customerId
      ? (await this.snapshotDb.getUsableCustomers(shopId)).find(c => c.customerId === pricingInput.customerId) ?? null
      : null;
    if (pricing.totals.dueAmount > 0 && !customer) return { ok: false, reason: 'MISSING_DUE_CUSTOMER' };
    if (pricingInput.customerId && !customer) return { ok: false, reason: 'CUSTOMER_UNAVAILABLE' };

    const document = buildOfflineInvoiceDocument({
      sellerProfile,
      fiscalYearStart,
      soldAt: pricingInput.soldAt,
      businessDate: mode === 'NoGst' ? inventory.businessDate : undefined,
      customer,
      customerName: pricingInput.customerName,
      customerPhone: pricingInput.customerPhone,
      pricing,
    });
    if (!document.ok) return { ok: false, reason: 'DOCUMENT_UNAVAILABLE', errorCode: document.errorCode };
    return { ok: true, pricing, document: document.draft, batches: catalog.batches, requestedByBatch: inventory.requestedByBatch };
  }

  /** Gives back exactly the number this sale took: same lease, same cursor, same claim. Anything else stays. */
  private async releaseInvoiceNumber(
    request: OfflineFinalizeRequest,
    consumedLeaseNextNumber: number,
    claim: InvoiceNumberClaim,
  ): Promise<void> {
    await this.leaseDb.rollbackConsumedInvoiceNumber(
      request.shopId,
      request.deviceId,
      request.fiscalYear,
      consumedLeaseNextNumber,
      claim,
    );
  }

  /**
   * An issuance that was cut off (tab closed, crash) leaves its claim on the lease. Whether or not its queue row made
   * it to disk, that number is never handed out again: the claim is settled with the cursor left advanced. If the
   * queue cannot be read, the outcome is unknown and nothing new is issued.
   */
  private async settleInterruptedClaim(request: OfflineFinalizeRequest): Promise<boolean> {
    try {
      const pending = await this.leaseDb.loadPendingClaim(request.shopId, request.deviceId, request.fiscalYear);
      if (!pending) return true;
      await this.queueDb.getQueuedSale(request.shopId, request.deviceId, pending.clientSaleId);
      await this.leaseDb.settleClaim(request.shopId, request.deviceId, request.fiscalYear, pending.clientSaleId);
      return true;
    } catch {
      return false;
    }
  }

  private permissionRefusal(decision: {
    readonly reason: OfflineIssuanceRefusal;
    readonly validUntil?: string;
  }): FinalizeFailure {
    return decision.validUntil
      ? { ok: false, reason: decision.reason, reconnectBy: decision.validUntil }
      : { ok: false, reason: decision.reason };
  }

}
