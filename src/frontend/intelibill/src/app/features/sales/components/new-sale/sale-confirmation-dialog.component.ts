import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { DialogFocusDirective } from '../../../../shared/accessibility/dialog-focus';
import { CommonModule } from '@angular/common';
import { Component, EventEmitter, Input, Output } from '@angular/core';
import { DialogModule } from 'primeng/dialog';
import { ButtonModule } from 'primeng/button';
import { TranslocoPipe } from '@jsverse/transloco';

export interface CreateSaleResponse {
  readonly expiryDecisions?:
    readonly import('../../../expiry/services/expiry.models').SavedSaleExpiryDecision[] | null;
  readonly saleId: string;
  readonly invoiceNumber: string;
  readonly totalAmount: number;
  readonly creditNoteAppliedAmount?: number;
  readonly creditNoteRedemptions?: readonly {
    readonly creditNoteId: string;
    readonly code: string;
    readonly appliedAmount: number;
  }[];
  readonly printTemplate?: 'a4' | 'thermal';
  readonly isOffline?: boolean;
}

@Component({
  selector: 'app-sale-confirmation-dialog',
  standalone: true,
  imports: [
    LocaleMoneyPipe,
    DialogFocusDirective,
    CommonModule,
    DialogModule,
    ButtonModule,
    TranslocoPipe,
  ],
  templateUrl: './sale-confirmation-dialog.component.html',
  styleUrl: './sale-confirmation-dialog.component.scss',
})
export class SaleConfirmationDialogComponent {
  @Input() visible = false;
  @Input() saleResult: CreateSaleResponse | null = null;
  @Input() titleKey = 'sales.newSale.confirmation.title';
  @Input() saleTypeLabel = 'sales.invoice.invoiceNumber';
  @Input() doneButtonLabel = 'sales.invoice.done';
  @Input() printA4ButtonLabel = 'sales.invoice.printA4';
  @Input() printThermalButtonLabel = 'sales.invoice.printThermal';
  /** A print view the browser refused to open in a new window; offered as a link instead. */
  @Input() blockedPrintUrl: string | null = null;

  @Output() closed = new EventEmitter<void>();
  @Output() printA4Requested = new EventEmitter<void>();
  @Output() printThermalRequested = new EventEmitter<void>();

  onClose(): void {
    this.closed.emit();
  }

  onPrintA4(): void {
    this.printA4Requested.emit();
  }

  onPrintThermal(): void {
    this.printThermalRequested.emit();
  }
}
