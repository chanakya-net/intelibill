import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  ViewChild,
} from '@angular/core';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSearch, LucideX } from '@lucide/angular';

import type { ExpenseStatusFilter } from '../services/expense.service';

interface StatusOption {
  readonly label: string;
  readonly value: ExpenseStatusFilter;
}

@Component({
  selector: 'app-expenses-filter-bar',
  standalone: true,
  imports: [IbKbdComponent, LucideSearch, LucideX, TranslocoPipe],
  templateUrl: './expenses-filter-bar.component.html',
  styleUrl: './expenses-filter-bar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExpensesFilterBarComponent {
  @ViewChild('searchInput') private searchInput?: ElementRef<HTMLInputElement>;

  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) statusFilter: ExpenseStatusFilter = 'all';

  @Output() readonly searchValueChange = new EventEmitter<string>();
  @Output() readonly statusFilterChange = new EventEmitter<ExpenseStatusFilter>();

  readonly statusOptions: StatusOption[] = [
    { label: 'common.all', value: 'all' },
    { label: 'expenses.active', value: 'active' },
    { label: 'expenses.voided', value: 'voided' },
  ];

  focusSearch(): void {
    const el = this.searchInput?.nativeElement;
    if (el) {
      el.focus();
      el.select();
    }
  }

  onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.onSearchChange(value);
  }

  onSearchChange(value: string): void {
    this.searchValueChange.emit(value);
  }

  onStatusSelect(event: Event): void {
    const value = (event.target as HTMLSelectElement).value as ExpenseStatusFilter;
    this.onStatusChange(value);
  }

  onStatusChange(statusFilter: ExpenseStatusFilter): void {
    this.statusFilterChange.emit(statusFilter);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }
}
