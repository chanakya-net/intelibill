import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
} from '@angular/core';
import {
  IbButtonDirective,
  IbPeriodPickerComponent,
  IbSegmentedControlComponent,
  type IbPeriodPickerMode,
  type IbSegmentedOption,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideCalendar,
  LucideChevronDown,
  LucideChevronLeft,
  LucideChevronRight,
} from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';

import {
  fiscalYearOfPeriod,
  formatFiscalMonthLabels,
  formatFiscalQuarterLabels,
  formatFiscalYearLabel,
  formatPeriodMonthLabel,
} from '../../../../shared/utils/period-labels';
import {
  currentIndianFiscalYear,
  type GstFilingFrequency,
  type Gstr1ReturnSlug,
} from '../../services/gst-returns.models';

const QUARTER_START_TO_INDEX: Readonly<Record<string, number>> = {
  '04': 1,
  '07': 2,
  '10': 3,
  '01': 4,
};

const YEAR_MONTH_RE = /^(\d{4})-(\d{2})$/;

function shiftYearMonth(value: string, deltaMonths: number): string | null {
  const match = YEAR_MONTH_RE.exec(value.trim());
  if (!match) {
    return null;
  }
  const totalMonths = Number(match[1]) * 12 + (Number(match[2]) - 1) + deltaMonths;
  if (totalMonths < 0) {
    return null;
  }
  const year = Math.floor(totalMonths / 12);
  const month = (totalMonths % 12) + 1;
  return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}`;
}

@Component({
  selector: 'app-gstr1-period-bar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    IbButtonDirective,
    IbPeriodPickerComponent,
    IbSegmentedControlComponent,
    LucideCalendar,
    LucideChevronDown,
    LucideChevronLeft,
    LucideChevronRight,
    TranslocoPipe,
  ],
  templateUrl: './gstr1-period-bar.component.html',
  styleUrl: './gstr1-period-bar.component.scss',
})
export class Gstr1PeriodBarComponent {
  private readonly transloco = inject(TranslocoService);

  readonly returnType = input.required<Gstr1ReturnSlug>();
  readonly period = input.required<string>();
  readonly filingFrequency = input<GstFilingFrequency>('Monthly');
  readonly gstin = input<string | null>(null);
  readonly locale = input('en-IN');
  readonly minPeriod = input<string | null>(null);
  readonly maxPeriod = input<string | null>(null);

  readonly returnTypeChange = output<Gstr1ReturnSlug>();
  readonly periodChange = output<string>();

  readonly pickerOpen = signal(false);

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

  readonly stepMonths = computed(() => (this.pickerMode() === 'quarter' ? 3 : 1));
  readonly yearLabel = computed(() => formatFiscalYearLabel(this.displayFiscalYear()));

  readonly activeFiscalYearLabel = computed(() => {
    const fy = fiscalYearOfPeriod(this.period()) ?? currentIndianFiscalYear();
    return formatFiscalYearLabel(fy);
  });

  readonly activePeriodLabel = computed(() => {
    const locale = this.locale();
    const current = this.period();
    if (this.pickerMode() === 'quarter') {
      const quarterNumber = QUARTER_START_TO_INDEX[current.slice(5, 7)] ?? 1;
      return this.transloco.translate('gstReturns.quarter', {
        n: quarterNumber,
        fy: this.activeFiscalYearLabel(),
      });
    }
    return formatPeriodMonthLabel(current, locale, 'short');
  });

  readonly showFiscalYearSuffix = computed(() => this.pickerMode() !== 'quarter');

  readonly frequencyKey = computed(() =>
    this.filingFrequency() === 'Quarterly'
      ? 'gstReturns.gstr1.frequency.quarterly'
      : 'gstReturns.gstr1.frequency.monthly',
  );

  readonly previousPeriodValue = computed(() =>
    shiftYearMonth(this.period(), -this.stepMonths()),
  );

  readonly nextPeriodValue = computed(() =>
    shiftYearMonth(this.period(), this.stepMonths()),
  );

  readonly canStepPrevious = computed(() => {
    const prev = this.previousPeriodValue();
    if (!prev) {
      return false;
    }
    const min = this.minPeriod();
    return !min || prev >= min;
  });

  readonly canStepNext = computed(() => {
    const next = this.nextPeriodValue();
    if (!next) {
      return false;
    }
    const max = this.maxPeriod();
    return !max || next <= max;
  });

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

  onPickerStateChanged(state: 'open' | 'closed'): void {
    this.pickerOpen.set(state === 'open');
  }

  onPickerClosed(): void {
    this.pickerOpen.set(false);
  }

  onStepPrevious(): void {
    const prev = this.previousPeriodValue();
    if (prev && this.canStepPrevious()) {
      this.periodChange.emit(prev);
    }
  }

  onStepNext(): void {
    const next = this.nextPeriodValue();
    if (next && this.canStepNext()) {
      this.periodChange.emit(next);
    }
  }

  onYearChange(year: number): void {
    this.displayFiscalYear.set(year);
  }

  onPeriodSelected(period: string): void {
    this.pickerOpen.set(false);
    this.periodChange.emit(period);
  }

  onTypeSelected(type: Gstr1ReturnSlug): void {
    this.returnTypeChange.emit(type);
  }
}
