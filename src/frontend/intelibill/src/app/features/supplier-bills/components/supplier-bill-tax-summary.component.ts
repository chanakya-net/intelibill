import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import type { SupplierBillDetail } from '@intelibill/api';
import { TranslocoPipe } from '@jsverse/transloco';
import { isUnionTerritoryWithoutLegislature } from '../../../shared/gst/gst-state-codes';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';

@Component({
  selector: 'app-supplier-bill-tax-summary',
  imports: [LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './supplier-bill-tax-summary.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillTaxSummaryComponent {
  readonly bill = input.required<SupplierBillDetail>();
  readonly entered = input<number | null>(null);

  protected readonly amounts = computed(() => {
    const bill = this.bill();
    return [
      { key: 'taxableValue', value: bill.taxableTotal },
      { key: 'igst', value: bill.igstTotal },
      { key: 'cgst', value: bill.cgstTotal },
      { key: isUnionTerritoryWithoutLegislature(bill.placeOfSupplyStateCode) ? 'utgst' : 'sgst', value: bill.sgstUtgstTotal },
      { key: 'cess', value: bill.cessTotal },
      { key: 'roundOff', value: bill.roundOff },
    ];
  });
}
