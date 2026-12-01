import { CommonModule, CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbPaginationComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideFunnelX, LucideSearch } from '@lucide/angular';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';

type LedgerSortKey = 'entryTypeLabel' | 'displayAmount' | 'balance' | 'entryDate' | 'notes';

type LedgerRow = {
  readonly id: string;
  readonly entryTypeLabel: string;
  readonly entryTypeClass: string;
  readonly isPayment: boolean;
  readonly displayAmount: number;
  readonly balance: number;
  readonly entryDate: string;
  readonly supplierReturnId?: string | null;
  readonly receiptId?: string | null;
  readonly notes: string | null;
};

@Component({
  selector: 'app-supplier-ledger-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    CurrencyPipe,
    PageSkeletonComponent,
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbPaginationComponent,
    IbTagComponent,
    LucideFunnelX,
    LucideSearch,
  ],
  templateUrl: './supplier-ledger-table.component.html',
  styleUrl: './supplier-ledger-table.component.scss',
})
export class SupplierLedgerTableComponent {
  private readonly entryRows = signal<LedgerRow[]>([]);
  protected readonly pageSize = 10;

  @Input({ required: true })
  set entries(entries: LedgerRow[]) {
    this.entryRows.set(entries ?? []);
    this.currentPage.set(1);
  }
  get entries(): LedgerRow[] {
    return this.entryRows();
  }

  @Input({ required: true }) loading = false;

  protected readonly searchValue = signal('');
  protected readonly sortKey = signal<LedgerSortKey>('entryDate');
  protected readonly sortDir = signal<1 | -1>(-1);
  protected readonly currentPage = signal(1);

  protected readonly filteredEntries = computed(() => {
    const query = this.searchValue().trim().toLowerCase();
    const entries = this.entryRows();
    const filtered = query
      ? entries.filter(
          (entry) =>
            entry.entryTypeLabel.toLowerCase().includes(query) ||
            (entry.notes ?? '').toLowerCase().includes(query) ||
            (entry.entryDate ?? '').includes(query),
        )
      : entries;

    const key = this.sortKey();
    const dir = this.sortDir();
    return [...filtered].sort((left, right) => {
      const a = left[key] ?? '';
      const b = right[key] ?? '';
      if (typeof a === 'number' && typeof b === 'number') {
        return (a - b) * dir;
      }
      return String(a).localeCompare(String(b)) * dir;
    });
  });

  protected readonly pagedEntries = computed(() => {
    const list = this.filteredEntries();
    const start = (this.currentPage() - 1) * this.pageSize;
    return list.slice(start, start + this.pageSize);
  });

  protected readonly totalAmount = computed(() =>
    this.entryRows().reduce((sum, entry) => sum + (entry.displayAmount ?? 0), 0),
  );

  onSearchChange(value: string): void {
    this.searchValue.set(value);
    this.currentPage.set(1);
  }

  toggleSort(key: LedgerSortKey): void {
    if (this.sortKey() === key) {
      this.sortDir.set(this.sortDir() === 1 ? -1 : 1);
    } else {
      this.sortKey.set(key);
      this.sortDir.set(key === 'entryDate' ? -1 : 1);
    }
    this.currentPage.set(1);
  }

  clearFilters(): void {
    this.searchValue.set('');
    this.sortKey.set('entryDate');
    this.sortDir.set(-1);
    this.currentPage.set(1);
  }

  formatSignedAmount(amount: number): string {
    const formatted = new Intl.NumberFormat('en-IN', {
      style: 'currency',
      currency: 'INR',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(Math.abs(amount));

    if (amount > 0) {
      return `+${formatted}`;
    }
    if (amount < 0) {
      return `-${formatted}`;
    }
    return formatted;
  }

  amountTone(amount: number): IbTagTone {
    if (amount > 0) {
      return 'danger';
    }
    if (amount < 0) {
      return 'success';
    }
    return 'neutral';
  }
}
