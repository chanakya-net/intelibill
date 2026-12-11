import { Injectable, inject, signal } from '@angular/core';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { type ScopeOwner, sameOwner } from '../../../core/context/shop-scope';
import type { AffectedSaleItem } from '../../../core/i18n/api-error-message.service';
import { type SalesCartDraftServiceItem, SalesCartIndexedDbService } from '../../../core/storage/sales-cart-indexeddb.service';
import type { AvailableBatchDto } from '../../inventory/services/inventory.models';
import type { SellableServiceDto, ServiceCartLine } from './sale.models';
import { affectedLineKey } from '../utils/affected-sale-line';

import {
  SERVICE_QUANTITY_SCALE, canDecreaseCartLine, canIncreaseCartLine, quantityArithmetic, refuseQuantity,
  type AddBatchResult, type CartDiscountAdjustment, type CartItem, type QuantityChangeResult,
} from './cart-quantity';
import { CartPricing } from './cart-pricing';

export {
  canDecreaseCartLine, canIncreaseCartLine, type AddBatchResult, type CartDiscountAdjustment,
  type CartItem, type QuantityChangeResult, type QuantityRefusal, type ServiceCartLine,
} from './cart-quantity';

/**
 * The cart being built on this device, and the user and shop it belongs to.
 *
 * The rows in memory always belong to `owner`, captured when they were loaded; they are saved under
 * that owner whatever the session says by then. On any change of user or shop the cart detaches:
 * a load still running for the old owner is dropped, the rows are saved under their owner and
 * cleared from memory before the next scope can read or overwrite them.
 */
@Injectable({ providedIn: 'root' })
export class SaleCartStateService extends CartPricing {
  private readonly cartStorage = inject(SalesCartIndexedDbService);
  private readonly shopContext = inject(ShopContextService);
  private cartLoadToken = 0;
  /** The owner's stored draft could not be read; writing now would replace rows nobody has seen. */
  private draftUnreadable = false;
  private readonly ownerSignal = signal<ScopeOwner | null>(null);

  readonly cart = signal<CartItem[]>([]);
  readonly serviceCart = signal<ServiceCartLine[]>([]);
  readonly cartBootstrapped = signal(false);
  /** Who the rows in memory belong to; null until a cart is loaded. */
  readonly owner = this.ownerSignal.asReadonly();
  /** The last save of this owner's cart failed; the rows are only in memory. */
  readonly draftSaveFailed = signal(false);

  constructor() {
    super();
    this.shopContext.onDetach(() => this.detach());
    // An empty cart has nothing to lose, so it never holds a switch back.
    this.shopContext.onLeave(async () =>
      (await this.persistCart()) || (this.cart().length === 0 && this.serviceCart().length === 0),
    );
  }

  async loadPersistedCart(
    owner: ScopeOwner,
    cartRetentionMs: number,
    onApplyDefaults?: (item: CartItem) => void,
  ): Promise<void> {
    if (!sameOwner(this.ownerSignal(), owner)) {
      // Rows of another owner never stay in memory beside this one's.
      void this.detach();
    }

    const token = ++this.cartLoadToken;
    this.cartBootstrapped.set(false);
    this.draftUnreadable = false;

    if (!owner.userId || !owner.shopId) {
      this.ownerSignal.set(null);
      this.cartBootstrapped.set(true);
      return;
    }

    this.ownerSignal.set(owner);
    try {
      const [rows, serviceRows] = await Promise.all([
        this.cartStorage.loadCart(owner, cartRetentionMs),
        this.cartStorage.loadServiceCart(owner, cartRetentionMs),
      ]);
      if (token !== this.cartLoadToken) {
        return;
      }

      if (this.cart().length === 0) {
        this.cart.set([...rows]);
        if (onApplyDefaults) {
          rows
            .filter((row) => !this.normalizeHsnCode(row.hsnCode))
            .forEach((row) => onApplyDefaults(row));
        }
      }

      if (this.serviceCart().length === 0) {
        this.serviceCart.set([...serviceRows]);
      }
    } catch {
      // The cart can still be used, but nothing is written over the draft that could not be read.
      if (token === this.cartLoadToken) {
        this.draftUnreadable = true;
        this.draftSaveFailed.set(true);
      }
    } finally {
      if (token === this.cartLoadToken) {
        this.cartBootstrapped.set(true);
      }
    }
  }

  /** Saves the rows in memory under their owner. Resolves false when the save failed. */
  async persistCart(): Promise<boolean> {
    const owner = this.ownerSignal();
    if (!owner || !this.cartBootstrapped()) {
      return true;
    }

    if (this.draftUnreadable) {
      this.draftSaveFailed.set(true);
      return false;
    }

    return this.writeDraft(owner, this.cart(), this.serviceCart());
  }

  /**
   * Leaves the current owner: drops any load still running for it, clears the rows from memory and
   * saves them under that owner. Synchronous up to the save, so nothing of the old owner remains in
   * memory once it returns; resolves false when the save failed.
   */
  detach(): Promise<boolean> {
    const owner = this.ownerSignal();
    const writable = this.cartBootstrapped() && !this.draftUnreadable;
    const cart = this.cart();
    const serviceCart = this.serviceCart();

    this.cartLoadToken++;
    this.draftUnreadable = false;
    this.ownerSignal.set(null);
    this.cart.set([]);
    this.serviceCart.set([]);
    this.cartBootstrapped.set(false);
    this.draftSaveFailed.set(false);

    if (!owner || !writable) {
      return Promise.resolve(true);
    }

    return this.writeDraft(owner, cart, serviceCart);
  }

  private async writeDraft(
    owner: ScopeOwner,
    cart: readonly CartItem[],
    serviceCart: readonly ServiceCartLine[],
  ): Promise<boolean> {
    let saved = true;
    try {
      if (cart.length === 0 && serviceCart.length === 0) {
        await this.cartStorage.clearCart(owner);
      } else {
        await this.cartStorage.saveCart(
          owner,
          cart,
          serviceCart.map((svc): SalesCartDraftServiceItem => ({
            kind: 'service',
            clientLineKey: svc.clientLineKey,
            serviceId: svc.serviceId,
            serviceName: svc.serviceName,
            serviceCode: svc.serviceCode,
            quantity: svc.quantity,
            unitPrice: svc.unitPrice,
            taxRatePercent: svc.taxRatePercent,
            taxIncluded: svc.taxIncluded,
            hsnCode: svc.hsnCode,
          })),
        );
      }
    } catch {
      saved = false;
    }

    // Reported only to the owner that is still in memory; a detached owner's page is gone.
    if (sameOwner(this.ownerSignal(), owner)) {
      this.draftSaveFailed.set(!saved);
    }
    return saved;
  }

  /**
   * Adds a quantity of a batch, onto its line when the batch is already in the cart. A quantity the batch's unit
   * cannot hold, or more than its stock, adds nothing; the line takes the batch's current unit and precision.
   */
  addBatchToCart(batch: AvailableBatchDto, quantityToAdd: number): AddBatchResult {
    if (batch.sellability?.allowed === false) return { added: false, addedLineKey: null, refusal: 'exceedsStock' };
    const availableQuantity = batch.availableQuantity ?? batch.quantity;
    const snapshotCostPrice = Number(batch.costPrice ?? 0);
    const unit = {
      uom: batch.uom ?? '',
      quantityScale: batch.quantityScale ?? 0,
      documentUnit: batch.documentUnit ?? 'NOS',
    };
    const items = this.cart();
    const existingIndex = items.findIndex((item) => item.inventoryBatchId === batch.inventoryBatchId);
    const existing = existingIndex >= 0 ? items[existingIndex] : null;
    const maxAvailable = availableQuantity;

    const amountRefusal = refuseQuantity(quantityToAdd, unit.quantityScale, null);
    if (amountRefusal) {
      return { added: false, addedLineKey: null, refusal: amountRefusal };
    }

    const nextQuantity = existing ? quantityArithmetic(existing.quantity + quantityToAdd) : quantityToAdd;
    const refusal = refuseQuantity(nextQuantity, unit.quantityScale, maxAvailable);
    if (refusal) {
      return { added: false, addedLineKey: null, refusal };
    }

    if (existing) {
      this.cart.set(
        items.map((item, index) =>
          index === existingIndex
            ? { ...item, ...unit, quantity: nextQuantity, availableQuantity: maxAvailable }
            : item,
        ),
      );
      return { added: true, addedLineKey: null };
    }

    const clientLineKey = crypto.randomUUID();
    this.cart.set([
      ...items,
      {
        clientLineKey,
        barcode: batch.barcode,
        itemName: batch.itemName,
        batchNumber: batch.batchNumber,
        inventoryBatchId: batch.inventoryBatchId,
        quantity: quantityToAdd,
        availableQuantity,
        expiryDate: batch.expiryDate,
        salesPrice: batch.salesPrice,
        mrp: batch.mrp,
        taxRatePercent: batch.taxRatePercent,
        taxIncluded: batch.taxIncluded,
        costPrice: Number.isFinite(snapshotCostPrice) ? Number(snapshotCostPrice.toFixed(2)) : 0,
        itemDiscountType: 0,
        itemDiscountValue: 0,
        hsnCode: this.normalizeHsnCode(batch.hsnCode),
        ...unit,
      },
    ]);
    return { added: true, addedLineKey: clientLineKey };
  }

  addServiceToCart(service: SellableServiceDto): string {
    const clientLineKey = crypto.randomUUID();
    this.serviceCart.update((items) => [
      ...items,
      {
        kind: 'service',
        clientLineKey,
        serviceId: service.serviceId,
        serviceName: service.name,
        serviceCode: service.code,
        quantity: 1,
        unitPrice: service.price,
        taxRatePercent: service.taxRatePercent,
        taxIncluded: service.taxIncluded,
        hsnCode: service.hsnCode,
      },
    ]);
    return clientLineKey;
  }

  /** One unit more, for every unit (one kilogram of a kg line), while that is in stock. */
  onIncreaseCartItem(index: number): void {
    const item = this.cart()[index];
    if (item && canIncreaseCartLine(item)) {
      this.setQuantity(item.clientLineKey, quantityArithmetic(item.quantity + 1));
    }
  }

  /** One unit less, for every unit, while at least one step of the unit would remain. */
  onDecreaseCartItem(index: number): void {
    const item = this.cart()[index];
    if (item && canDecreaseCartLine(item)) {
      this.setQuantity(item.clientLineKey, quantityArithmetic(item.quantity - 1));
    }
  }

  /**
   * Sets a goods line to exactly this quantity in one change. A quantity that is not positive, needs more decimals
   * than the line's unit allows, or exceeds its stock is refused and the line is left as it was: nothing is rounded,
   * truncated or clamped.
   */
  setQuantity(lineKey: string, value: number): QuantityChangeResult {
    const item = this.cart().find((line) => line.clientLineKey === lineKey);
    if (!item) {
      return 'notFound';
    }

    const refusal = refuseQuantity(value, item.quantityScale, item.availableQuantity);
    if (refusal) {
      return refusal;
    }
    if (value === item.quantity) {
      return 'unchanged';
    }

    this.updateItem(lineKey, (line) => ({ ...line, quantity: value }));
    return 'ok';
  }

  canDecreaseCartItem(index: number): boolean {
    const item = this.cart()[index];
    return !!item && canDecreaseCartLine(item);
  }

  onRemoveCartItem(index: number): void {
    this.cart.update((items) => items.filter((_, i) => i !== index));
  }

  onIncreaseServiceItem(clientLineKey: string): void {
    this.serviceCart.update((items) =>
      items.map((item) =>
        item.clientLineKey === clientLineKey
          ? { ...item, quantity: item.quantity + 1 }
          : item
      )
    );
  }

  onDecreaseServiceItem(clientLineKey: string): void {
    this.serviceCart.update((items) =>
      items.map((item) =>
        item.clientLineKey === clientLineKey && item.quantity > 1
          ? { ...item, quantity: item.quantity - 1 }
          : item
      )
    );
  }

  onRemoveServiceItem(clientLineKey: string): void {
    this.serviceCart.update((items) => items.filter((item) => item.clientLineKey !== clientLineKey));
  }

  setServiceUnitPrice(clientLineKey: string, value: number): void {
    const price = Number.isFinite(value) && value >= 0 ? Number(value.toFixed(2)) : 0;
    this.serviceCart.update((items) =>
      items.map((item) =>
        item.clientLineKey === clientLineKey ? { ...item, unitPrice: price } : item
      )
    );
  }

  /** Sets a service line to exactly this whole quantity; a fraction or a non-positive value is refused, not truncated. */
  setServiceQuantity(clientLineKey: string, value: number): QuantityChangeResult {
    const item = this.serviceCart().find((line) => line.clientLineKey === clientLineKey);
    if (!item) {
      return 'notFound';
    }

    const refusal = refuseQuantity(value, SERVICE_QUANTITY_SCALE, null);
    if (refusal) {
      return refusal;
    }
    if (value === item.quantity) {
      return 'unchanged';
    }

    this.serviceCart.update((items) =>
      items.map((line) => (line.clientLineKey === clientLineKey ? { ...line, quantity: value } : line)),
    );
    return 'ok';
  }

  onClearCart(): void {
    this.cart.set([]);
    this.serviceCart.set([]);
  }

  setItemDiscountType(clientLineKey: string, type: 0 | 1 | 2): void {
    this.updateItem(clientLineKey, (item) => ({
      ...item,
      itemDiscountType: type,
      itemDiscountValue: type === 0 ? 0 : item.itemDiscountValue,
    }));
  }

  setItemDiscountValue(clientLineKey: string, value: number): void {
    this.updateItem(clientLineKey, (item) => ({ ...item, itemDiscountValue: value }));
  }

  setItemTaxRatePercent(clientLineKey: string, value: number): void {
    this.updateItem(clientLineKey, (item) => ({ ...item, taxRatePercent: value }));
  }

  applyDiscountAdjustments(adjustments: readonly CartDiscountAdjustment[]): void {
    if (adjustments.length === 0) {
      return;
    }

    const adjustmentsByKey = new Map(
      adjustments.map((adjustment) => [adjustment.clientLineKey, adjustment] as const),
    );

    this.cart.update((items) => {
      let changed = false;
      const nextItems = items.map((item) => {
        const adjustment = adjustmentsByKey.get(item.clientLineKey);
        if (!adjustment) {
          return item;
        }
        if (
          item.itemDiscountType === adjustment.nextType &&
          item.itemDiscountValue === adjustment.nextValue
        ) {
          return item;
        }

        changed = true;
        return {
          ...item,
          itemDiscountType: adjustment.nextType,
          itemDiscountValue: adjustment.nextValue,
        };
      });

      return changed ? nextItems : items;
    });
  }

  applyResolvedHsnCodeIfMissing(clientLineKey: string, value: string | null | undefined): void {
    const normalized = this.normalizeHsnCode(value);
    if (!normalized) {
      return;
    }

    this.cart.update((items) => {
      let changed = false;
      const nextItems = items.map((item) => {
        if (item.clientLineKey !== clientLineKey || this.normalizeHsnCode(item.hsnCode)) {
          return item;
        }

        changed = true;
        return { ...item, hsnCode: normalized };
      });

      return changed ? nextItems : items;
    });
  }

  /**
   * Clears the HSN of the lines a Sale.HsnCodeMismatch refusal names. The server takes the item master's code for a
   * line that sends none, so the next attempt cannot be refused for the same stale code.
   */
  resetHsnCodes(affected: readonly AffectedSaleItem[]): void {
    const keys = new Set(
      affected
        .map((line) => affectedLineKey(this.cart(), this.serviceCart(), line))
        .filter((key): key is string => key !== null),
    );
    if (keys.size === 0) {
      return;
    }

    const cleared = <T extends { clientLineKey: string; hsnCode?: string | null }>(line: T): T =>
      keys.has(line.clientLineKey) && line.hsnCode ? { ...line, hsnCode: null } : line;
    this.cart.update((items) => items.map(cleared));
    this.serviceCart.update((items) => items.map(cleared));
  }

  normalizeHsnCode(value: string | null | undefined): string | null {
    const trimmed = (value ?? '').trim();
    return trimmed.length > 0 ? trimmed : null;
  }

  private updateItem(clientLineKey: string, mutate: (item: CartItem) => CartItem): void {
    if (!clientLineKey) {
      return;
    }

    this.cart.update((items) => {
      let changed = false;
      const nextItems = items.map((item) => {
        if (item.clientLineKey !== clientLineKey) {
          return item;
        }

        changed = true;
        return mutate(item);
      });

      return changed ? nextItems : items;
    });
  }

}
