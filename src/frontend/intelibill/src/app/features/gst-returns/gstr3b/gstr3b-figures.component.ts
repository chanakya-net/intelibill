import { DatePipe, DecimalPipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import type { Gstr3bAdjustment, Gstr3bAmounts, Gstr3bFigures, Gstr3bReclaim, Gstr3bRow } from './gstr3b.models';

@Component({
  selector: 'app-gstr3b-figures',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, DecimalPipe, NgTemplateOutlet, IbButtonDirective, RouterLink, TranslocoPipe],
  templateUrl: './gstr3b-figures.component.html',
  styleUrl: './gstr3b-figures.component.scss',
})
export class Gstr3bFiguresComponent {
  readonly figures = input.required<Gstr3bFigures>();
  readonly periodEnd = input.required<string>();
  readonly editable = input(false);
  readonly record = output<Gstr3bRow>();
  readonly reverse = output<Gstr3bAdjustment>();
  readonly reclaim = output<Gstr3bReclaim>();

  protected readonly amountKeys = ['taxableValue', 'igst', 'cgst', 'sgst', 'cess'] as const;
  protected readonly canReclaim = computed(() => this.editable()
    && this.figures().rows.some((row) => row.code === 'R4A5' && row.allowedBases.includes('Reclaim')));
  protected readonly inwardRows = computed(() => this.figures().rows.filter((row) => this.isInward(row)));
  protected readonly rows = computed(() => this.figures().rows.filter((row) => !this.isInward(row) && row.code !== 'R32'));
  protected readonly statementPeriod = computed(() => this.figures().statements[0]?.period ?? this.periodEnd().slice(0, 7));
  protected readonly openCaseCount = computed(() => this.figures().checklist
    .find((check) => check.code === 'Gstr2bOpenCases')?.count ?? 0);
  protected readonly reversed = computed(() => new Set(this.figures().adjustments.map((item) => item.reversesAdjustmentId)));

  protected totalTax(amounts?: Gstr3bAmounts | null): number {
    return amounts ? amounts.igst + amounts.cgst + amounts.sgst + amounts.cess : 0;
  }

  protected keysFor(row: Gstr3bRow) {
    if (row.code.startsWith('R4')) return this.amountKeys.slice(1);
    if (row.code === 'R31c' || row.code === 'R31e') return this.amountKeys.slice(0, 1);
    return this.amountKeys;
  }

  protected documentNumber(id: string): string {
    return this.figures().rcmDocuments?.find((document) => document.id === id)?.documentNumber ?? id;
  }

  protected rcmMissingKey(reference: { missingNumber: boolean; missingDate: boolean }): string {
    if (reference.missingNumber && reference.missingDate) return 'gstReturns.gstr3b.referenceBoth';
    return reference.missingNumber ? 'gstReturns.gstr3b.referenceNumber' : 'gstReturns.gstr3b.referenceDate';
  }

  private isInward(row: Gstr3bRow): boolean {
    return row.code === 'R5CompExemptNil' || row.code === 'R5NonGst';
  }
}
