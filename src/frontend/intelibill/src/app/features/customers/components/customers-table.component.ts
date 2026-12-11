import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbPaginationComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePencil, LucidePlus, LucideUsers } from '@lucide/angular';

import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import type { Customer } from '../services/customer.service';
import { creditPolicyLabelKey } from '../utils/credit-policy.util';
import {
  customerStatus as deriveCustomerStatus,
  customerStatusClass as deriveCustomerStatusClass,
  customerStatusLabelKey as deriveCustomerStatusLabelKey,
  customerUsageLabel as deriveCustomerUsageLabel,
  customerUsagePercent as deriveCustomerUsagePercent,
} from '../utils/customer-status.util';

@Component({
  selector: 'app-customers-table',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LocaleMoneyPipe,
    LucidePencil,
    LucidePlus,
    TranslocoPipe,
  ],
  templateUrl: './customers-table.component.html',
  styleUrl: './customers-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomersTableComponent {
  @Input({ required: true }) customers: readonly Customer[] = [];
  @Input() visibleRows = 0;
  @Input() totalRows = 0;
  @Input() pageNumber = 1;
  @Input() pageSize = 20;

  @Output() readonly pageChange = new EventEmitter<{ page: number; rows: number }>();
  @Output() readonly openCustomerAccount = new EventEmitter<Customer>();
  @Output() readonly openEditCustomer = new EventEmitter<Customer>();
  @Output() readonly newTransaction = new EventEmitter<Customer>();

  readonly emptyIcon = LucideUsers.icon;

  readonly customerStatus = deriveCustomerStatus;
  readonly customerStatusLabelKey = deriveCustomerStatusLabelKey;
  readonly customerStatusClass = deriveCustomerStatusClass;
  readonly customerUsagePercent = deriveCustomerUsagePercent;
  readonly customerUsageLabel = deriveCustomerUsageLabel;
  readonly creditPolicyLabelKey = creditPolicyLabelKey;

  get tableCustomers(): Customer[] {
    return [...this.customers];
  }

  get firstVisibleRow(): number {
    return this.totalRows ? (this.pageNumber - 1) * this.pageSize + 1 : 0;
  }

  get lastVisibleRow(): number {
    return Math.min(this.pageNumber * this.pageSize, this.totalRows);
  }

  statusTone(customer: Customer): IbTagTone {
    const status = this.customerStatus(customer);
    if (status === 'outstanding') {
      return 'warn';
    }
    if (status === 'inCredit') {
      return 'info';
    }
    if (status === 'inactive') {
      return 'neutral';
    }
    return 'success';
  }

  onPageChange(event: { page?: number; rows?: number }): void {
    const rows = event.rows ?? this.pageSize;
    this.pageChange.emit({ page: rows !== this.pageSize ? 1 : (event.page ?? 0) + 1, rows });
  }

  onIbPageChange(nextPage: number): void {
    this.pageChange.emit({ page: nextPage, rows: this.pageSize });
  }

  onPageSizeChange(rows: number): void {
    this.pageChange.emit({ page: 1, rows });
  }

  onOpenCustomerAccount(customer: Customer): void {
    this.openCustomerAccount.emit(customer);
  }

  onOpenEditCustomer(customer: Customer): void {
    this.openEditCustomer.emit(customer);
  }

  onNewTransaction(customer: Customer, event?: MouseEvent): void {
    event?.stopPropagation();
    this.newTransaction.emit(customer);
  }

  customerInitials(name: string): string {
    const words = name.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].substring(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  customerAvatarColor(name: string): string {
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
    for (let index = 0; index < name.length; index++) {
      hash = name.charCodeAt(index) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }
}
