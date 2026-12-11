import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output, output } from '@angular/core';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbPaginationComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePencil, LucideReceipt } from '@lucide/angular';

import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import type { ExpenseListItemDto } from '../services/expense.service';

@Component({
  selector: 'app-expenses-table',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LocaleBusinessDatePipe,
    LocaleInstantPipe,
    LocaleMoneyPipe,
    LucidePencil,
    TranslocoPipe,
  ],
  templateUrl: './expenses-table.component.html',
  styleUrl: './expenses-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExpensesTableComponent {
  @Input({ required: true }) expenses: readonly ExpenseListItemDto[] = [];
  @Input() visibleRows = 0;
  @Input() totalRows = 0;
  @Input() pageSize = 20;
  @Input() canManageExpenses = false;
  @Input() currentPage = 1;

  @Output() readonly correctExpense = new EventEmitter<string>();
  @Output() readonly pageChange = new EventEmitter<number>();
  readonly pageSizeChange = output<number>();

  readonly emptyIcon = LucideReceipt.icon;

  get tableExpenses(): ExpenseListItemDto[] {
    return [...this.expenses];
  }

  onCorrectExpense(expenseId: string): void {
    this.correctExpense.emit(expenseId);
  }

  onPageChange(page: number): void {
    this.pageChange.emit(page);
  }

  categoryInitials(categoryName: string): string {
    const words = categoryName.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].substring(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  categoryAvatarColor(categoryName: string): string {
    const colors = [
      '#b45309',
      '#0369a1',
      '#047857',
      '#7c3aed',
      '#be123c',
      '#c2410c',
      '#0f766e',
      '#1d4ed8',
    ];
    let hash = 0;
    for (let index = 0; index < categoryName.length; index++) {
      hash = categoryName.charCodeAt(index) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }
}
