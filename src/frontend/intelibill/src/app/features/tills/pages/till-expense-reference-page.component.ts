import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft } from '@lucide/angular';

import { type ExpenseDto, ExpenseService } from '../../expenses/services/expense.service';

@Component({
  selector: 'app-till-expense-reference',
  standalone: true,
  imports: [
    CurrencyPipe,
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    RouterLink,
    TranslocoPipe,
  ],
  templateUrl: './till-expense-reference-page.component.html',
  styleUrl: './till-expense-reference-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillExpenseReferencePageComponent {
  private readonly api = inject(ExpenseService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly expense = signal<ExpenseDto | null>(null);
  readonly error = signal(false);

  constructor() {
    const id = this.route.snapshot.paramMap.get('expenseId');
    if (id) {
      this.api
        .getExpenseById(id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (e) => this.expense.set(e),
          error: () => this.error.set(true),
        });
    }
  }
}
