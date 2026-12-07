import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { outcomes, type CaseStatus, type Match, type MatchCase, type Outcome, type Page, type Query } from './gstr2b.models';

@Component({
  selector: 'app-gstr2b-records',
  imports: [FormsModule, TranslocoPipe, IbButtonDirective],
  templateUrl: './gstr2b-records.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Gstr2bRecordsComponent {
  readonly kind = input.required<'matches' | 'cases'>();
  readonly query = input.required<Query>();
  readonly result = input<Page<Match> | Page<MatchCase> | null>(null);
  readonly busy = input(false);
  readonly changed = output<Query>();
  readonly selected = output<string>();
  protected readonly outcomes = outcomes;
  protected readonly caseList = computed(() => this.kind() === 'cases');
  protected readonly pagination = computed(() => {
    const { page, pageSize } = this.query();
    const total = this.result()?.total ?? 0;
    return { page, pages: Math.max(1, Math.ceil(total / pageSize)), total, previous: page - 1, next: page + 1 };
  });

  protected outcome(value: Outcome | ''): void {
    this.changed.emit({ ...this.query(), page: 1, outcome: value || undefined });
  }

  protected status(value: CaseStatus | ''): void {
    this.changed.emit({ ...this.query(), page: 1, status: value || undefined });
  }

  protected gstin(value: string): void {
    this.changed.emit({ ...this.query(), page: 1, supplierGstin: value.trim().toUpperCase() || undefined });
  }

  protected page(page: number): void {
    this.changed.emit({ ...this.query(), page });
  }
}
