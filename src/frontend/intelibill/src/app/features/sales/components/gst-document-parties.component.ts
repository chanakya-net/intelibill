import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import type { InvoiceDocumentBuyer, InvoiceDocumentSeller } from '../services/sale.models';
import { hasDistinctSellerTradeName } from './sale-invoice-document.util';

/**
 * Presentational seller, document-meta and buyer block shared by GST A4 documents
 * (tax invoices, bills of supply and GST credit notes). Renders only frozen snapshot facts.
 */
@Component({
  selector: 'app-gst-document-parties',
  standalone: true,
  imports: [LocaleBusinessDatePipe, TranslocoPipe],
  templateUrl: './gst-document-parties.component.html',
  styleUrl: './gst-document-parties.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GstDocumentPartiesComponent {
  readonly seller = input.required<InvoiceDocumentSeller>();
  readonly buyer = input.required<InvoiceDocumentBuyer>();
  readonly titleKey = input.required<string>();
  readonly numberLabelKey = input.required<string>();
  readonly documentNumber = input<string | null>(null);
  readonly dateLabelKey = input.required<string>();
  readonly businessDate = input.required<string>();
  readonly placeOfSupplyStateCode = input.required<string>();
  readonly placeOfSupplyStateName = input.required<string>();
  readonly reverseCharge = input<boolean>(false);

  readonly showTradeName = computed(() => hasDistinctSellerTradeName(this.seller()));
  readonly reverseChargeKey = computed(() =>
    this.reverseCharge() ? 'sales.invoice.reverseChargeYes' : 'sales.invoice.reverseChargeNo',
  );
}
