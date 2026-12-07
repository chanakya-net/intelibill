import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { amountHeads, imsAdvice, outcomes, type ExportKind, type Summary } from './gstr2b.models';

@Component({
  selector: 'app-gstr2b-summary',
  imports: [DatePipe, DecimalPipe, TranslocoPipe, IbButtonDirective],
  templateUrl: './gstr2b-summary.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bSummaryComponent {
  readonly summary = input.required<Summary>();
  readonly disabled = input(false);
  readonly rematch = output<void>();
  readonly download = output<ExportKind>();
  protected readonly heads = amountHeads;
  protected readonly outcomes = outcomes;
  protected readonly advice = imsAdvice;
}
