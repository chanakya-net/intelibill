import type { SalesCartDraftItem } from '../../../core/storage/sales-cart-indexeddb.service';
import { fitsQuantityScale, normalizeQuantity, quantityStep } from '../../../shared/quantity/quantity-input';
import { QUANTITY_SCALE_MAX } from '../../../shared/quantity/quantity-units';

export type CartItem = SalesCartDraftItem;

export type { ServiceCartLine } from './sale.models';

/** What became of a requested quantity: applied, already so, or refused with the line left as it was. */
export type QuantityChangeResult = 'ok' | 'unchanged' | 'notFound' | 'notPositive' | 'tooPrecise' | 'exceedsStock';

export type QuantityRefusal = Extract<QuantityChangeResult, 'notPositive' | 'tooPrecise' | 'exceedsStock'>;

export interface AddBatchResult {
  readonly added: boolean;
  readonly addedLineKey: string | null;
  /** Why nothing was added, when the quantity itself was refused. */
  readonly refusal?: QuantityRefusal;
}

/** Service lines are whole units in the cart. */
export const SERVICE_QUANTITY_SCALE = 0;

/**
 * A sum or difference of stored quantities (each at most three decimals) without binary float noise. It is taken at
 * the storage scale, never the line's, so a value off the line's scale stays off it and is refused rather than rounded.
 */
export function quantityArithmetic(value: number): number {
  return normalizeQuantity(value, QUANTITY_SCALE_MAX);
}

/** Minus is offered while one unit less still leaves at least one step of the line's unit. */
export function canDecreaseCartLine(line: Pick<CartItem, 'quantity' | 'quantityScale'>): boolean {
  return quantityArithmetic(line.quantity - 1) >= quantityStep(line.quantityScale);
}

/** Plus is offered while one more unit is in stock. */
export function canIncreaseCartLine(line: Pick<CartItem, 'quantity' | 'quantityScale' | 'availableQuantity'>): boolean {
  return quantityArithmetic(line.quantity + 1) <= line.availableQuantity;
}

/** Why a quantity cannot stand for a line of this precision and stock, or null when it can. */
export function refuseQuantity(value: number, scale: number, available: number | null): QuantityRefusal | null {
  if (!Number.isFinite(value) || value <= 0) return 'notPositive';
  if (!fitsQuantityScale(value, scale)) return 'tooPrecise';
  if (available !== null && value > available) return 'exceedsStock';
  return null;
}

export interface CartDiscountAdjustment {
  readonly clientLineKey: string;
  readonly nextType: 0 | 1 | 2;
  readonly nextValue: number;
}
