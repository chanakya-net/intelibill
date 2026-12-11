import { CommonModule } from '@angular/common';
import {
  type OnChanges,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  inject,
  input,
} from '@angular/core';
import { type AbstractControl, FormsModule } from '@angular/forms';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck, LucideInfo, LucidePencil } from '@lucide/angular';

import type { SalePreviewDto } from '../../../../features/sales/services/sale.models';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';

let checkoutSummarySequence = 0;

@Component({
  selector: 'app-cart-checkout-summary',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LocaleMoneyPipe,
    LucideCheck,
    LucideInfo,
    LucidePencil,
    TranslocoPipe,
  ],
  templateUrl: './cart-checkout-summary.component.html',
  styleUrl: './cart-checkout-summary.component.scss',
})
export class CartCheckoutSummaryComponent implements OnChanges {
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });

  readonly controlPrefix = `checkout-summary-${++checkoutSummarySequence}`;
  readonly submitShortcutKeys: readonly string[] =
    this.shortcuts?.formatCombo('Mod+Enter') ?? ['Ctrl', '↵'];

  settledTotalAmount: number | null = null;

  readonly noGstOnline = input(false);

  @Input() preview: SalePreviewDto | null = null;
  @Input() loading = false;
  @Input() totalAmount = 0;
  @Input() subtotalAmount = 0;
  @Input() totalTaxAmount = 0;
  @Input() totalDiscountAmount = 0;
  @Input() saleDiscountType: 0 | 1 | 2 = 0;
  @Input() saleDiscountValue = 0;
  @Input() isSaleDiscountEligible = false;
  @Input() isDiscountEditorOpen = false;
  @Input() instantDiscountTypeOptions: { value: 0 | 1 | 2; labelKey: string }[] = [];
  @Input() saleDiscountError = '';
  @Input() balanceDue = 0;
  @Input() paymentSplitError = '';
  @Input() isSubmitting = false;
  @Input() tradingBlocked = false;
  @Input() cartLength = 0;
  @Input() customerForm: AbstractControl | null = null;
  @Input() paymentForm: AbstractControl | null = null;

  @Output() readonly saleDiscountEditorToggled = new EventEmitter<void>();
  @Output() readonly saleDiscountTypeChanged = new EventEmitter<0 | 1 | 2>();
  @Output() readonly saleDiscountValueChanged = new EventEmitter<number>();
  @Output() readonly submitRequested = new EventEmitter<void>();

  ngOnChanges(): void {
    if (!this.loading) {
      this.settledTotalAmount = this.cartLength ? this.totalAmount : null;
    }
  }

  get formInvalid(): boolean {
    return !!this.customerForm?.invalid || !!this.paymentForm?.invalid;
  }

  get recordedCost(): number | null {
    const lines = this.preview?.lines;
    if (!lines?.length || !lines.every(
      (line): line is typeof line & { economics: NonNullable<typeof line.economics> } => !!line.economics,
    )) {
      return null;
    }
    return lines.reduce((sum, line) => sum + line.economics.economicCost, 0);
  }

  get grossProfit(): number | null {
    if (this.recordedCost === null || !this.preview) {
      return null;
    }
    return this.preview.totalTaxableAmount - this.recordedCost;
  }

  get configuredSaleDiscountPercent(): number | null {
    return this.preview?.configuredSaleRule?.percentage ?? null;
  }

  isDiscountEditorEnabled(): boolean {
    if (this.loading) {
      return false;
    }

    return !this.preview || this.isSaleDiscountEligible;
  }

  get computedSubtotal(): number {
    if (!this.preview) {
      return this.subtotalAmount;
    }

    return this.preview.totalAmount - this.preview.totalTaxAmount;
  }

  toggleEditor(): void {
    this.saleDiscountEditorToggled.emit();
  }

  onDiscountTypeChanged(value: 0 | 1 | 2 | null): void {
    this.saleDiscountTypeChanged.emit((value ?? 0));
  }

  onDiscountValueChanged(value: number | null): void {
    this.saleDiscountValueChanged.emit(Number(value ?? 0));
  }

  onSubmit(): void {
    this.submitRequested.emit();
  }
}
