import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { IbDataTableComponent, IbEmptyStateComponent, type IbTableColumn } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideFileSpreadsheet } from '@lucide/angular';

import type { Gstr1SectionId, Gstr1SectionsDto } from '../../services/gst-returns.models';
import { buildGstr1SectionColumns, type Gstr1TableRow } from './gstr1-section-columns';

const DATE_ONLY_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

@Component({
  selector: 'app-gstr1-section-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbDataTableComponent, IbEmptyStateComponent, TranslocoPipe],
  templateUrl: './gstr1-section-table.component.html',
})
export class Gstr1SectionTableComponent {
  private readonly transloco = inject(TranslocoService);

  readonly section = input.required<Gstr1SectionId>();
  readonly sections = input<Gstr1SectionsDto | null>(null);
  readonly loading = input(false);
  readonly locale = input('en-IN');

  readonly emptyIcon = LucideFileSpreadsheet.icon;

  readonly rows = computed<readonly Gstr1TableRow[]>(() => {
    const all = this.sections();
    if (!all) {
      return [];
    }
    return all[this.section()] as readonly Gstr1TableRow[];
  });

  readonly columns = computed<readonly IbTableColumn<Gstr1TableRow>[]>(() => {
    const locale = this.locale();
    return buildGstr1SectionColumns(this.section(), {
      t: (key) => this.transloco.translate(key),
      money: (value) => this.formatMoney(value, locale),
      date: (value) => this.formatDate(value, locale),
      rate: (value) => `${value}%`,
      number: (value) => new Intl.NumberFormat(locale).format(value),
    });
  });

  readonly trackRow = (row: Gstr1TableRow, index: number): string => {
    if ('invoiceNumber' in row) {
      return `${row.invoiceNumber}-${row.rate}-${index}`;
    }
    if ('noteNumber' in row) {
      return `${row.noteNumber}-${row.rate}-${index}`;
    }
    if ('hsn' in row) {
      return `${row.hsn}-${row.uqc}-${row.rate}-${index}`;
    }
    if ('series' in row) {
      return `${row.documentType}-${row.series}-${row.from}`;
    }
    if ('supplyType' in row) {
      return `${row.supplyType}-${index}`;
    }
    return String(index);
  };

  private formatMoney(value: number, locale: string): string {
    if (!Number.isFinite(value)) {
      return '—';
    }
    return new Intl.NumberFormat(locale, {
      style: 'currency',
      currency: 'INR',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(value);
  }

  private formatDate(value: string, locale: string): string {
    const match = DATE_ONLY_PATTERN.exec(value);
    if (!match) {
      return value || '—';
    }
    const date = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])));
    return new Intl.DateTimeFormat(locale, {
      dateStyle: 'medium',
      timeZone: 'UTC',
    }).format(date);
  }
}
