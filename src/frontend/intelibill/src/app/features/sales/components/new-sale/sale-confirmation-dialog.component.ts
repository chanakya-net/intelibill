import type { SavedSaleExpiryDecision } from '../../../expiry/services/expiry.models';
import { CommonModule, DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideCheck,
  LucideCircleCheck,
  LucideClock,
  LucideFileText,
  LucidePrinter,
} from '@lucide/angular';

import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { SalesDialogFocusDirective } from '../../utils/sales-dialog-focus.directive';

export interface CreateSaleResponse {
  readonly expiryDecisions?:
    readonly SavedSaleExpiryDecision[] | null;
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
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    IbButtonDirective,
    IbDialogComponent,
    LocaleMoneyPipe,
    LucideCheck,
    LucideCircleCheck,
    LucideClock,
    LucideFileText,
    LucidePrinter,
    SalesDialogFocusDirective,
    TranslocoPipe,
  ],
  templateUrl: './sale-confirmation-dialog.component.html',
  styleUrl: './sale-confirmation-dialog.component.scss',
})
export class SaleConfirmationDialogComponent {
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly visibleSignal = signal(false);

  @Input()
  get visible(): boolean {
    return this.visibleSignal();
  }
  set visible(value: boolean) {
    this.visibleSignal.set(value);
  }
  @Input() saleResult: CreateSaleResponse | null = null;
  @Input() titleKey = 'sales.newSale.confirmation.title';
  @Input() saleTypeLabel = 'sales.invoice.invoiceNumber';
  @Input() doneButtonLabel = 'sales.invoice.done';
  @Input() printA4ButtonLabel = 'sales.invoice.printA4';
  @Input() printThermalButtonLabel = 'sales.invoice.printThermal';
  private readonly blockedPrintUrlSignal = signal<string | null>(null);

  /** A print view the browser refused to open in a new window; offered as a link instead. */
  @Input()
  get blockedPrintUrl(): string | null {
    return this.blockedPrintUrlSignal();
  }
  set blockedPrintUrl(value: string | null) {
    this.blockedPrintUrlSignal.set(value);
  }

  @Output() readonly closed = new EventEmitter<void>();
  @Output() readonly printA4Requested = new EventEmitter<void>();
  @Output() readonly printThermalRequested = new EventEmitter<void>();

  constructor() {
    const onKeydown = (event: KeyboardEvent): void => {
      if (event.key === 'Escape' && this.visibleSignal()) {
        event.preventDefault();
        event.stopPropagation();
        this.onClose();
      }
    };
    this.document.addEventListener('keydown', onKeydown);
    this.destroyRef.onDestroy(() => this.document.removeEventListener('keydown', onKeydown));
  }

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
