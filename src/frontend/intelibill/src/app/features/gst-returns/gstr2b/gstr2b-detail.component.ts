import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import type { CaseDetail } from './gstr2b.models';

const amountFields = [
  { field: 'taxable', flag: 2, code: 'Taxable' }, { field: 'igst', flag: 4, code: 'Igst' }, { field: 'cgst', flag: 8, code: 'Cgst' },
  { field: 'sgst', flag: 16, code: 'Sgst' }, { field: 'cess', flag: 32, code: 'Cess' },
  { field: 'documentValue', flag: 256, code: 'DocumentValue' },
] as const;

@Component({
  selector: 'app-gstr2b-detail',
  imports: [TranslocoPipe, DatePipe, DecimalPipe, RouterLink, IbButtonDirective],
  templateUrl: './gstr2b-detail.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bDetailComponent {
  readonly detail = input.required<CaseDetail>();
  readonly closed = output<void>();
  protected readonly differences = computed(() => {
    const detail = this.detail();
    return amountFields.map(({ field, flag, code }) => ({
      field,
      differs: hasDifference(detail.differences, flag, code) || Boolean(detail.deltas?.[field]),
      portal: detail.portal?.amounts[field],
      books: detail.books?.amounts[field],
      delta: detail.deltas?.[field],
    }));
  });
  protected readonly metadataDifferences = computed(() => [
    { label: 'date', flag: 1, code: 'Date' },
    { label: 'placeOfSupply', flag: 64, code: 'PlaceOfSupply' },
    { label: 'reverseCharge', flag: 128, code: 'ReverseCharge' },
  ].filter(({ flag, code }) => hasDifference(this.detail().differences, flag, code)));
}

function hasDifference(differences: number | string, flag: number, code: string): boolean {
  return typeof differences === 'string' ? differences.split(', ').includes(code) : Boolean(differences & flag);
}
