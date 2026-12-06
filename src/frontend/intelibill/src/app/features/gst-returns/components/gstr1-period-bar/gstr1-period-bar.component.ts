import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output } from '@angular/core';
import {
  IbPeriodPickerComponent,
  IbSegmentedControlComponent,
  type IbPeriodPickerMode,
  type IbSegmentedOption,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { inject } from '@angular/core';

import {
  fiscalYearOfPeriod,
  formatFiscalMonthLabels,
  formatFiscalQuarterLabels,
  formatFiscalYearLabel,
} from '../../../../shared/utils/period-labels';
import {
  currentIndianFiscalYear,
  type GstFilingFrequency,
  type Gstr1ReturnSlug,
} from '../../services/gst-returns.models';

@Component({
  selector: 'app-gstr1-period-bar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbPeriodPickerComponent, IbSegmentedControlComponent, TranslocoPipe],
  templateUrl: './gstr1-period-bar.component.html',
  styleUrl: './gstr1-period-bar.component.scss',
})
export class Gstr1PeriodBarComponent {
  private readonly transloco = inject(TranslocoService);

  readonly returnType = input.required<Gstr1ReturnSlug>();
  readonly period = input.required<string>();
  readonly filingFrequency = input<GstFilingFrequency>('Monthly');
  readonly locale = input('en-IN');
  readonly minPeriod = input<string | null>(null);
  readonly maxPeriod = input<string | null>(null);

  readonly returnTypeChange = output<Gstr1ReturnSlug>();
  readonly periodChange = output<string>();

  readonly displayFiscalYear = linkedSignal<string, number>({
    source: this.period,
    computation: (period) => fiscalYearOfPeriod(period) ?? currentIndianFiscalYear(),
  });

  readonly pickerMode = computed<IbPeriodPickerMode>(() =>
    this.returnType() === 'gstr1' && this.filingFrequency() === 'Quarterly' ? 'quarter' : 'month',
  );

  readonly showTypeSelector = computed(
    () => this.filingFrequency() === 'Quarterly' || this.returnType() === 'iff',
  );

  readonly yearLabel = computed(() => formatFiscalYearLabel(this.displayFiscalYear()));

  readonly monthLabels = computed(() =>
    formatFiscalMonthLabels(this.locale(), { monthFormat: 'short' }),
  );

  readonly quarterLabels = computed(() => {
    this.locale();
    return formatFiscalQuarterLabels(this.displayFiscalYear(), ({ n, fy }) =>
      this.transloco.translate('gstReturns.quarter', { n, fy }),
    );
  });

  readonly typeOptions = computed<readonly IbSegmentedOption<Gstr1ReturnSlug>[]>(() => {
    this.locale();
    return [
      { value: 'gstr1', label: this.transloco.translate('gstReturns.gstr1.type.gstr1') },
      { value: 'iff', label: this.transloco.translate('gstReturns.gstr1.type.iff') },
    ];
  });

  onYearChange(year: number): void {
    this.displayFiscalYear.set(year);
  }

  onPeriodSelected(period: string): void {
    this.periodChange.emit(period);
  }

  onTypeSelected(type: Gstr1ReturnSlug): void {
    this.returnTypeChange.emit(type);
  }
}
