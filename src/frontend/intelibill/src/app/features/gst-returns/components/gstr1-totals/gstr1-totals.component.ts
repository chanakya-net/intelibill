import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { IbKpiStripComponent, type IbKpiItem } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import type { Gstr1TotalsDto } from '../../services/gst-returns.models';

@Component({
  selector: 'app-gstr1-totals',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbKpiStripComponent, TranslocoPipe],
  template: `
    <ib-kpi-strip
      [items]="kpiItems()"
      [ariaLabel]="'gstReturns.gstr1.totalsAria' | transloco"
    />
  `,
})
export class Gstr1TotalsComponent {
  private readonly transloco = inject(TranslocoService);

  readonly totals = input<Gstr1TotalsDto | null>(null);
  readonly locale = input('en-IN');

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    const data = this.totals();
    const locale = this.locale();
    const money = (value: number | undefined) => this.formatInr(value, locale);
    const count = (value: number | undefined) =>
      typeof value === 'number' && Number.isFinite(value)
        ? new Intl.NumberFormat(locale).format(value)
        : '—';

    const items: IbKpiItem[] = [
      {
        id: 'taxable',
        label: this.transloco.translate('gstReturns.gstr1.columns.taxableValue'),
        value: money(data?.taxableValue),
        tone: 'primary',
      },
      {
        id: 'igst',
        label: this.transloco.translate('gstReturns.gstr1.columns.igst'),
        value: money(data?.igst),
        tone: 'neutral',
      },
      {
        id: 'cgst',
        label: this.transloco.translate('gstReturns.gstr1.columns.cgst'),
        value: money(data?.cgst),
        tone: 'neutral',
      },
      {
        id: 'sgstUtgst',
        label: this.transloco.translate('gstReturns.gstr1.columns.sgstUtgst'),
        value: money(data?.sgstUtgst),
        tone: 'neutral',
      },
    ];

    if (data && data.cess > 0) {
      items.push({
        id: 'cess',
        label: this.transloco.translate('gstReturns.gstr1.columns.cess'),
        value: money(data.cess),
        tone: 'neutral',
      });
    }

    items.push({
      id: 'documents',
      label: this.transloco.translate('gstReturns.gstr1.totals.documents'),
      value: count(data?.documentCount),
      tone: 'success',
    });

    return items;
  });

  private formatInr(value: number | undefined, locale: string): string {
    if (typeof value !== 'number' || !Number.isFinite(value)) {
      return '—';
    }
    return new Intl.NumberFormat(locale, {
      style: 'currency',
      currency: 'INR',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(value);
  }
}
