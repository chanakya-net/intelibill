import { CommonModule, CurrencyPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbPaginationComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucidePencil, LucideUsers, LucideWallet } from '@lucide/angular';

import { Supplier } from '../services/supplier.service';
import { SuppliersFilterBarComponent } from './suppliers-filter-bar.component';

@Component({
  selector: 'app-suppliers-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    CurrencyPipe,
    FormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbPaginationComponent,
    IbTagComponent,
    LucidePencil,
    LucideUsers,
    LucideWallet,
    SuppliersFilterBarComponent,
  ],
  templateUrl: './suppliers-table.component.html',
  styleUrl: './suppliers-table.component.scss',
})
export class SuppliersTableComponent {
  private readonly transloco = inject(TranslocoService);

  readonly suppliers = input.required<readonly Supplier[]>();
  readonly pageSizeOptions = [20, 50, 100] as const;

  @Input() canManageSuppliers = false;
  @Input() canMakePayment = false;
  @Input() pageNumber = 1;
  @Input() pageSize = 20;
  @Input() totalRows = 0;
  @Input() search = '';
  @Input() status: 'all' | 'active' | 'inactive' = 'all';

  @Output() pageChange = new EventEmitter<{ page: number; rows: number }>();
  @Output() openSupplierDetail = new EventEmitter<Supplier>();
  @Output() editSupplier = new EventEmitter<Supplier>();
  @Output() makePayment = new EventEmitter<Supplier>();
  @Output() searchChange = new EventEmitter<string>();
  @Output() statusChange = new EventEmitter<'all' | 'active' | 'inactive'>();

  readonly searchValue = signal('');
  readonly statusFilter = signal<'all' | 'active' | 'inactive'>('all');
  readonly filteredSuppliers = computed(() => [...this.suppliers()]);

  get tableSuppliers(): Supplier[] {
    return [...this.suppliers()];
  }

  pageSummaryText(): string {
    const start = this.totalRows ? (this.pageNumber - 1) * this.pageSize + 1 : 0;
    const end = Math.min(this.pageNumber * this.pageSize, this.totalRows);
    return this.transloco.translate('partyDirectory.pageSummary', {
      start,
      end,
      total: this.totalRows,
    });
  }

  onIbPageChange(page: number): void {
    this.pageChange.emit({ page, rows: this.pageSize });
  }

  onPageSizeChange(rows: number): void {
    this.pageChange.emit({ page: 1, rows });
  }

  onPageChange(event: { page?: number; rows?: number }): void {
    const rows = event.rows ?? this.pageSize;
    this.pageChange.emit({ page: rows !== this.pageSize ? 1 : (event.page ?? 0) + 1, rows });
  }

  onSearchChange(value: string): void {
    this.searchChange.emit(value);
  }

  onStatusChange(value: 'all' | 'active' | 'inactive'): void {
    this.statusChange.emit(value);
  }

  supplierInitials(name: string): string {
    const words = name.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].substring(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  supplierAvatarColor(name: string): string {
    const colors = [
      '#c2410c',
      '#0369a1',
      '#047857',
      '#7c3aed',
      '#be123c',
      '#b45309',
      '#0f766e',
      '#1d4ed8',
    ];
    let hash = 0;
    for (let i = 0; i < name.length; i += 1) {
      hash = name.charCodeAt(i) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }

  onOpenSupplierDetail(supplier: Supplier): void {
    this.openSupplierDetail.emit(supplier);
  }

  onOpenEditSupplier(supplier: Supplier): void {
    this.editSupplier.emit(supplier);
  }

  onOpenMakePayment(supplier: Supplier): void {
    this.makePayment.emit(supplier);
  }

  formatCurrency(amount: number): string {
    return new Intl.NumberFormat('en-IN', {
      style: 'currency',
      currency: 'INR',
    }).format(amount);
  }

  getBalanceLabel(supplier: Supplier): string {
    if (supplier.balanceDue > 0) {
      return this.transloco.translate('suppliers.balanceLabels.amountDue', {
        amount: this.formatCurrency(supplier.balanceDue),
      });
    }
    if (supplier.balanceDue < 0) {
      return this.transloco.translate('suppliers.balanceLabels.extraPayment', {
        amount: this.formatCurrency(Math.abs(supplier.balanceDue)),
      });
    }
    return this.transloco.translate('suppliers.balanceLabels.none');
  }
}
