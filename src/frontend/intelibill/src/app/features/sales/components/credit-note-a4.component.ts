import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import type {
  CreditNoteDocumentLine,
  GstCreditNoteDocument,
  GstCreditNoteStatus,
} from '../services/sale.models';
import { GstDocumentPartiesComponent } from './gst-document-parties.component';
import { GstDocumentTaxSummaryComponent } from './gst-document-tax-summary.component';
import { lineTaxAmount } from './sale-invoice-document.util';

interface CreditNoteDisplayLine {
  readonly line: CreditNoteDocumentLine;
  readonly taxAmount: number;
}

/**
 * Presentational A4 GST credit note printout. Renders exclusively from the frozen
 * credit-note snapshot so later edits to shop, customer or item data never alter an issued copy.
 */
@Component({
  selector: 'app-credit-note-a4',
  standalone: true,
  imports: [
    GstDocumentPartiesComponent,
    GstDocumentTaxSummaryComponent,
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    TranslocoPipe,
  ],
  templateUrl: './credit-note-a4.component.html',
  styleUrl: './credit-note-a4.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreditNoteA4Component {
  readonly document = input.required<GstCreditNoteDocument>();
  readonly status = input<GstCreditNoteStatus>('Issued');
  readonly voidReason = input<string | null>(null);

  readonly isCancelled = computed(() => this.status() === 'Cancelled');
  readonly statusKey = computed(() =>
    this.isCancelled() ? 'sales.gstCreditNote.status.cancelled' : 'sales.gstCreditNote.status.issued',
  );
  readonly reasonKey = computed(() => 'sales.gstCreditNote.reason.salesReturn');
  readonly linesWithTax = computed<readonly CreditNoteDisplayLine[]>(() =>
    this.document().lines.map((line) => ({
      line,
      taxAmount: lineTaxAmount(line),
    })),
  );
}
