import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import type { TaxComponent } from '../services/sale.models';
import { groupTaxComponents } from './sale-invoice-document.util';

/**
 * Presentational GST tax component summary table shared by A4 invoices and GST credit notes.
 * Groups components by tax head and rate; renders nothing when no tax components exist.
 */
@Component({
  selector: 'app-gst-document-tax-summary',
  standalone: true,
  imports: [LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './gst-document-tax-summary.component.html',
  styleUrl: './gst-document-tax-summary.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GstDocumentTaxSummaryComponent {
  readonly components = input.required<readonly TaxComponent[]>();
  readonly rows = computed(() => groupTaxComponents(this.components()));
}
