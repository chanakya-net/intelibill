import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { IbButtonDirective, IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideBanknote,
  LucideCreditCard,
  LucideSmartphone,
  LucideWallet,
} from '@lucide/angular';

import type { LocalizedError } from '../../../../core/i18n/api-error-message.service';
import type {
  AppliedCreditNote,
  CreditNoteVerifyResponseDto,
  PaymentMethod,
} from '../../../../features/sales/services/sale.models';
import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { TillPostingFieldsComponent } from '../../../tills/components/till-posting-fields.component';

export interface PaymentMethodOption {
  readonly value: number;
  readonly label: PaymentMethod;
}

let paymentSectionSequence = 0;

@Component({
  selector: 'app-sale-payment-section',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    IbButtonDirective,
    IbKbdComponent,
    LocaleInstantPipe,
    LocaleMoneyPipe,
    LucideBanknote,
    LucideCreditCard,
    LucideSmartphone,
    LucideWallet,
    TillPostingFieldsComponent,
    TranslocoPipe,
  ],
  templateUrl: './sale-payment-section.component.html',
  styleUrl: './sale-payment-section.component.scss',
})
export class SalePaymentSectionComponent {
  readonly controlPrefix = `sale-payment-${++paymentSectionSequence}`;
  @Input() paymentMethods: PaymentMethodOption[] = [];
  @Input() selectedMethod: PaymentMethod = 'Cash';
  @Input() paidAmount = 0;
  @Input() dueAmount = 0;
  @Input() isOfflineMode = false;
  @Input() totalAmount = 0;
  @Input() canUseCredit = true;
  @Input() showDueAmount = false;
  @Input() dueAmountDisabled = false;
  @Input() paymentSplitError = '';
  @Input() localizedError?: LocalizedError;
  @Input() isSubmitting = false;

  // Credit note verification inputs
  @Input() creditNoteCode = '';
  @Input() isCreditNoteVerifying = false;
  @Input() verifiedCreditNote: CreditNoteVerifyResponseDto | null = null;
  @Input() creditNoteError = '';
  @Input() canApplyCreditNote = false;
  @Input() appliedCreditNotes: readonly AppliedCreditNote[] = [];
  @Input() appliedCreditNotesTotal = 0;
  @Input() remainingPayableAmount = 0;
  @Input() creditNoteCustomerMismatchWarning = false;
  @Input() creditNoteCustomerMismatchConfirmed = false;

  @Output() readonly methodChanged = new EventEmitter<PaymentMethod>();
  @Output() readonly paidAmountChanged = new EventEmitter<number | null>();
  @Output() readonly dueAmountChanged = new EventEmitter<number | null>();

  // Credit note verification outputs
  @Output() readonly creditNoteCodeChanged = new EventEmitter<string>();
  @Output() readonly creditNoteVerifyRequested = new EventEmitter<void>();
  @Output() readonly creditNoteApplyRequested = new EventEmitter<void>();
  @Output() readonly appliedCreditNoteAmountChanged = new EventEmitter<{
    creditNoteId: string;
    amount: number | null;
  }>();
  @Output() readonly appliedCreditNoteRemoved = new EventEmitter<string>();
  @Output() readonly creditNoteCustomerMismatchConfirmedChanged = new EventEmitter<boolean>();
  @Output() readonly creditNoteCustomerMismatchCancelled = new EventEmitter<void>();

  fieldError(field: string) {
    return this.localizedError?.fieldErrors.find((error) => error.field === field);
  }

  paymentDescriptions(field: string): string | undefined {
    return (
      [
        this.paymentSplitError ? `${this.controlPrefix}-split-error` : '',
        this.fieldError(field) ? `${this.controlPrefix}-${field}-server-error` : '',
      ]
        .filter(Boolean)
        .join(' ') || undefined
    );
  }

  onMethodChange(value: PaymentMethod): void {
    this.methodChanged.emit(value);
  }

  paymentMethodLabelKey(method: PaymentMethod): string {
    return `sales.newSale.paymentMethods.${method.toLowerCase()}`;
  }

  onPaidAmountInput(event: Event): void {
    const target = event.target;
    if (target instanceof HTMLInputElement) {
      this.onPaidAmountChange(target.value);
    }
  }

  onPaidAmountChange(value: number | string | null): void {
    this.paidAmountChanged.emit(this.normalizeAmount(value));
  }

  onDueAmountInput(event: Event): void {
    const target = event.target;
    if (target instanceof HTMLInputElement) {
      this.onDueAmountChange(target.value);
    }
  }

  onDueAmountChange(value: number | string | null): void {
    this.dueAmountChanged.emit(this.normalizeAmount(value));
  }

  onCreditNoteCodeInput(event: Event): void {
    const target = event.target;
    if (target instanceof HTMLInputElement) {
      this.onCreditNoteCodeChange(target.value);
    }
  }

  onCreditNoteCodeChange(value: string): void {
    this.creditNoteCodeChanged.emit(value);
  }

  onCreditNoteVerifyClick(): void {
    this.creditNoteVerifyRequested.emit();
  }

  onCreditNoteApplyClick(): void {
    this.creditNoteApplyRequested.emit();
  }

  onAppliedCreditNoteAmountInput(creditNoteId: string, event: Event): void {
    const target = event.target;
    if (target instanceof HTMLInputElement) {
      this.onAppliedCreditNoteAmountChange(creditNoteId, target.value);
    }
  }

  onAppliedCreditNoteAmountChange(creditNoteId: string, amount: number | string | null): void {
    this.appliedCreditNoteAmountChanged.emit({
      creditNoteId,
      amount: this.normalizeAmount(amount),
    });
  }

  private normalizeAmount(value: number | string | null): number | null {
    if (value === null || value === '') {
      return null;
    }
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : null;
  }

  getMaxAmountForAppliedCreditNote(note: AppliedCreditNote): number {
    return Math.min(note.availableBalance, this.remainingPayableAmount + note.amount);
  }

  onAppliedCreditNoteRemoveClick(creditNoteId: string): void {
    this.appliedCreditNoteRemoved.emit(creditNoteId);
  }

  onCreditNoteCustomerMismatchConfirmedChange(confirmed: boolean): void {
    this.creditNoteCustomerMismatchConfirmedChanged.emit(confirmed);
  }

  onCreditNoteCustomerMismatchCancelClick(): void {
    this.creditNoteCustomerMismatchCancelled.emit();
  }
}
