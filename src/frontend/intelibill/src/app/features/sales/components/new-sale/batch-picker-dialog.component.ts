import { CommonModule } from '@angular/common';
import {
  type ElementRef,
  type OnChanges,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  viewChild,
  viewChildren,
} from '@angular/core';
import { IbButtonDirective, IbDialogComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideShoppingCart } from '@lucide/angular';

import { LocaleBusinessDatePipe } from '../../../../shared/pipes/locale-business-date.pipe';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { QuantityFieldComponent } from '../../../../shared/quantity/quantity-field.component';
import { expiryStatusKey } from '../../../expiry/services/expiry-policy-evaluator';
import type {
  SellableDto,
  SellableGoodsDto,
  SellableServiceDto,
} from '../../../sales/services/sale.models';
import { SalesDialogFocusDirective } from '../../utils/sales-dialog-focus.directive';

let batchPickerSequence = 0;

@Component({
  selector: 'app-batch-picker-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    IbButtonDirective,
    IbDialogComponent,
    IbTagComponent,
    PageSkeletonComponent,
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    LucideShoppingCart,
    QuantityFieldComponent,
    SalesDialogFocusDirective,
    TranslocoPipe,
  ],
  templateUrl: './batch-picker-dialog.component.html',
  styleUrl: './batch-picker-dialog.component.scss',
})
export class BatchPickerDialogComponent implements OnChanges {
  readonly quantityInputId = `batch-picker-quantity-${++batchPickerSequence}`;
  readonly expiryStatusKey = expiryStatusKey;

  @Input() visible = false;
  @Input() batches: readonly SellableDto[] = [];
  @Input() loading = false;
  @Input() quantity = 1;

  @Output() readonly batchSelected = new EventEmitter<SellableDto>();
  @Output() readonly closed = new EventEmitter<void>();
  @Output() readonly quantityChanged = new EventEmitter<number>();

  selectedBatch: SellableDto | null = null;

  private readonly batchOptions = viewChildren<ElementRef<HTMLElement>>('batchOption');
  private readonly quantityField = viewChild(QuantityFieldComponent);

  ngOnChanges(): void {
    if (!this.visible || (this.selectedBatch && !this.batches.includes(this.selectedBatch))) {
      this.selectedBatch = null;
    }
  }

  isGoods(sellable: SellableDto): sellable is SellableGoodsDto {
    return sellable.kind === 'Goods';
  }

  isService(sellable: SellableDto): sellable is SellableServiceDto {
    return sellable.kind === 'Service';
  }

  canAdd(batch: SellableDto): boolean {
    return (
      batch.kind === 'Service' ||
      (batch.sellability?.allowed !== false && (batch.availableQuantity ?? batch.quantity) > 0)
    );
  }

  available(batch: SellableGoodsDto): number {
    return batch.availableQuantity ?? batch.quantity;
  }

  get orderedBatches(): readonly SellableDto[] {
    return [...this.batches].sort((a, b) => {
      if (a.kind !== 'Goods' || b.kind !== 'Goods') {
        return a.kind === b.kind ? 0 : a.kind === 'Goods' ? -1 : 1;
      }
      return (
        a.itemName.localeCompare(b.itemName) ||
        Number(!this.canAdd(a)) - Number(!this.canAdd(b)) ||
        (a.expiryDate ?? '9999-12-31').localeCompare(b.expiryDate ?? '9999-12-31') ||
        a.batchNumber.localeCompare(b.batchNumber) ||
        a.inventoryBatchId.localeCompare(b.inventoryBatchId)
      );
    });
  }

  protected get tabbableBatch(): SellableDto | undefined {
    return this.selectedBatch ?? this.orderedBatches.find((batch) => this.canAdd(batch));
  }

  protected moveBatchFocus(event: Event, offset: -1 | 1): void {
    event.preventDefault();
    const rows = this.batchOptions()
      .map((option) => option.nativeElement)
      .filter((option) => option.getAttribute('aria-disabled') !== 'true');
    const current = rows.findIndex((option) => option === event.currentTarget);
    if (current >= 0) {
      rows[current + offset]?.focus();
    }
  }

  onSelectBatch(batch: SellableDto): void {
    this.selectedBatch = this.canAdd(batch) ? batch : null;
  }

  protected submitSelection(event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    this.onAddToCart();
  }

  onAddToCart(): void {
    if (!this.selectedBatch || !this.canAdd(this.selectedBatch)) {
      return;
    }

    // Whatever is typed must stand as this item's quantity before anything is added; the field says why if not.
    if (this.quantityField()?.commit() === false) {
      return;
    }

    this.batchSelected.emit(this.selectedBatch);
  }

  onClose(): void {
    this.selectedBatch = null;
    this.closed.emit();
  }

  /** The quantity field committed a valid quantity for the selected sellable's unit. */
  onQuantityChanged(value: number): void {
    this.quantity = value;
    this.quantityChanged.emit(value);
  }

  /** Decimal places the selected sellable's quantity may carry; service lines are whole units in the cart. */
  quantityScaleOf(sellable: SellableDto): number {
    return sellable.kind === 'Goods' ? (sellable.quantityScale ?? 0) : 0;
  }

  unitLabelOf(sellable: SellableDto): string {
    return sellable.kind === 'Goods' ? (sellable.uom ?? '') : '';
  }

  getDisplayName(sellable: SellableDto): string {
    return sellable.kind === 'Goods' ? sellable.itemName : sellable.name;
  }

  getDisplayPrice(sellable: SellableDto): number {
    return sellable.kind === 'Goods' ? sellable.salesPrice : sellable.price;
  }

  getDisplayId(sellable: SellableDto): string {
    return sellable.kind === 'Goods' ? sellable.batchNumber : sellable.code;
  }
}
