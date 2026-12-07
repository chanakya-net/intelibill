import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { GST_SUPPLY_CLASSES, type GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import {
  SUPPLIER_BILL_ITC_ELIGIBILITY,
  SUPPLIER_BILL_ITC_NATURE,
  SUPPLIER_BILL_UQC,
  type BillEntryLine,
} from '../services/supplier-bill-entry';

@Component({
  selector: 'app-supplier-bill-line',
  imports: [FormsModule, IbButtonDirective, LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './supplier-bill-line.component.html',
  styleUrl: './supplier-bill-line.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillLineComponent {
  readonly line = input.required<BillEntryLine>();
  readonly number = input.required<number>();
  readonly disabled = input(false);
  readonly changed = output<Partial<BillEntryLine>>();
  readonly removed = output<void>();

  protected readonly classes = GST_SUPPLY_CLASSES;
  protected readonly units = SUPPLIER_BILL_UQC;
  protected readonly eligibility = SUPPLIER_BILL_ITC_ELIGIBILITY;
  protected readonly natures = SUPPLIER_BILL_ITC_NATURE;
  protected readonly taxable = computed(() => this.line().supplyClass === 'Taxable');

  protected setClass(supplyClass: GstSupplyClass): void {
    const amounts = supplyClass === 'Taxable'
      ? { ratePercent: null }
      : { ratePercent: 0, cessRatePercent: 0, taxOverride: null };
    this.changed.emit({ supplyClass, ...amounts });
  }

  protected setNature(itcNature: BillEntryLine['itcNature']): void {
    const uqc = itcNature === 'InputServices' ? 'NA' : this.line().uqc === 'NA' ? 'NOS' : this.line().uqc;
    this.changed.emit({ itcNature, uqc });
  }
}
