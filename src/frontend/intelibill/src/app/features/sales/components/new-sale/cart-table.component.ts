import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  input,
  Output,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideMinus,
  LucidePlus,
  LucideShoppingCart,
  LucideSlidersHorizontal,
  LucideTrash,
} from '@lucide/angular';

import {
  type CartItem,
  type ServiceCartLine,
  canDecreaseCartLine,
} from '../../../../features/sales/services/sale-cart-state.service';
import type { SalePreviewDto, SalePreviewLineDto } from '../../../../features/sales/services/sale.models';
import { LocaleBusinessDatePipe } from '../../../../shared/pipes/locale-business-date.pipe';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { QuantityFieldComponent } from '../../../../shared/quantity/quantity-field.component';
import { normalizeQuantity } from '../../../../shared/quantity/quantity-input';
import { QUANTITY_SCALE_MAX } from '../../../../shared/quantity/quantity-units';
import { expiryStatusKey } from '../../../expiry/services/expiry-policy-evaluator';

export interface CartQuantityChangedEvent {
  readonly itemId: string;
  readonly qty: number;
}

export interface CartLineTextEvent {
  readonly itemId: string;
  readonly value: string;
}

export interface CartLineNumberEvent {
  readonly itemId: string;
  readonly value: number;
}

export interface InstantDiscountOption {
  readonly value: 0 | 1 | 2;
  readonly labelKey: string;
}

let cartTableSequence = 0;

@Component({
  selector: 'app-cart-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbTagComponent,
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    LucideMinus,
    LucidePlus,
    LucideShoppingCart,
    LucideSlidersHorizontal,
    LucideTrash,
    QuantityFieldComponent,
    TranslocoPipe,
  ],
  templateUrl: './cart-table.component.html',
  styleUrl: './cart-table.component.scss',
})
export class CartTableComponent {
  readonly cartInstance = ++cartTableSequence;
  readonly controlPrefix = `cart-${this.cartInstance}`;
  readonly expiryStatusKey = expiryStatusKey;

  readonly noGstOnline = input(false);

  @Input() cartItems: CartItem[] = [];
  @Input() serviceCartItems: ServiceCartLine[] = [];
  @Input() showGroupedSections = false;
  @Input() highlightedRowKeys: Set<string> = new Set();
  @Input() errorRowKeys: ReadonlySet<string> = new Set();
  @Input() checkoutPreview: SalePreviewDto | null = null;
  @Input() saleDiscountType = 0 as 0 | 1 | 2;
  @Input() saleDiscountError = '';
  @Input() isLineDiscountEditorOpen: (itemId: string) => boolean = () => false;
  @Input() hasTax: (item: CartItem) => boolean = () => false;
  @Input() canIncrease: (item: CartItem) => boolean = () => false;
  @Input() canDecrease = (item: CartItem): boolean => canDecreaseCartLine(item);
  @Input() getLineSubtotal: (item: CartItem) => number = () => 0;
  @Input() getLineTaxAmount: (item: CartItem) => number = () => 0;
  @Input() getLineTotal: (item: CartItem) => number = () => 0;
  @Input() getUnitSubtotal: (item: CartItem) => number = () => 0;
  @Input() getUnitTaxAmount: (item: CartItem) => number = () => 0;
  @Input() getUnitFinalPrice: (item: CartItem) => number = () => 0;
  @Input() getServiceLineTotal: (item: ServiceCartLine) => number = () => 0;
  @Input() getPreviewLine: (itemId: string) => SalePreviewLineDto | null = () => null;
  @Input() getCartItemHsnError: (itemId: string) => string = () => '';
  @Input() getCartItemTaxError: (itemId: string) => string = () => '';
  @Input() getCartItemDiscountError: (itemId: string) => string = () => '';
  @Input() instantDiscountTypeOptions: InstantDiscountOption[] = [];
  @Input() totalAmount = 0;

  @Output() readonly quantityChanged = new EventEmitter<CartQuantityChangedEvent>();
  @Output() readonly itemRemoved = new EventEmitter<string>();
  @Output() readonly serviceUnitPriceChanged = new EventEmitter<CartLineNumberEvent>();
  @Output() readonly cartItemTaxRateChange = new EventEmitter<CartLineNumberEvent>();
  @Output() readonly cartItemDiscountTypeChange = new EventEmitter<CartLineNumberEvent>();
  @Output() readonly cartItemDiscountValueChange = new EventEmitter<CartLineTextEvent>();
  @Output() readonly lineDiscountEditorToggled = new EventEmitter<string>();

  /**
   * A line keeps its row when its quantity or price changes, so the field being typed in, or the button tabbed to
   * after it commits, keeps focus.
   */
  readonly trackLine = (_index: number, line: { readonly clientLineKey: string }): string =>
    line.clientLineKey;

  lineNumber(item: CartItem | ServiceCartLine): number {
    const goodsIndex = this.cartItems.findIndex(
      (line) => line.clientLineKey === item.clientLineKey,
    );
    if (goodsIndex !== -1) {
      return goodsIndex + 1;
    }
    return (
      this.cartItems.length +
      this.serviceCartItems.findIndex((line) => line.clientLineKey === item.clientLineKey) +
      1
    );
  }

  controlId(item: CartItem | ServiceCartLine, field: string): string {
    return `${this.controlPrefix}-${item.clientLineKey}-${field}`;
  }

  expiryDecision(item: CartItem) {
    return this.checkoutPreview?.expiryDecisions?.find(
      (x) => x.inventoryBatchId === item.inventoryBatchId,
    )?.decision;
  }

  /** Plus is one unit more for every unit (one kilogram of a kg line). */
  increase(item: CartItem): void {
    this.quantityChanged.emit({ itemId: item.clientLineKey, qty: stepped(item.quantity + 1) });
  }

  /** Minus is one unit less, and only while at least one step of the unit would remain. */
  decrease(item: CartItem): void {
    if (this.canDecrease(item)) {
      this.quantityChanged.emit({ itemId: item.clientLineKey, qty: stepped(item.quantity - 1) });
    }
  }

  /** A quantity the line's field committed, exactly as entered. */
  setQuantity(itemId: string, qty: number): void {
    this.quantityChanged.emit({ itemId, qty });
  }

  remove(itemId: string): void {
    this.itemRemoved.emit(itemId);
  }

  emitTaxRate(itemId: string, value: number | null): void {
    const n = Number(value ?? 0);
    const normalized = Number.isFinite(n) ? Number(n.toFixed(2)) : 0;
    this.cartItemTaxRateChange.emit({ itemId, value: normalized });
  }

  emitDiscountType(itemId: string, value: number | null): void {
    this.cartItemDiscountTypeChange.emit({ itemId, value: Number(value ?? 0) });
  }

  emitDiscountValue(itemId: string, value: number | null): void {
    const n = Number(value ?? 0);
    const normalized = Number.isFinite(n) ? Number(n.toFixed(2)) : 0;
    this.cartItemDiscountValueChange.emit({ itemId, value: normalized.toString() });
  }

  toggleLineDiscountEditor(itemId: string): void {
    this.lineDiscountEditorToggled.emit(itemId);
  }

  emitServiceUnitPrice(itemId: string, value: number | null): void {
    const n = Number(value ?? 0);
    const normalized = Number.isFinite(n) ? Number(n.toFixed(2)) : 0;
    this.serviceUnitPriceChanged.emit({ itemId, value: normalized });
  }
}

/** One unit more or less of a stored quantity, without binary float noise (1.1 - 1 is 0.1). */
function stepped(value: number): number {
  return normalizeQuantity(value, QUANTITY_SCALE_MAX);
}
