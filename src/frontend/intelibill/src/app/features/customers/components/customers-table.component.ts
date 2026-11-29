import { PaginatorModule } from 'primeng/paginator';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { CommonModule } from '@angular/common';
import { Component, EventEmitter, Input, Output } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { AvatarModule } from 'primeng/avatar';
import { ButtonModule } from 'primeng/button';
import { CardModule } from 'primeng/card';
import { TagModule } from 'primeng/tag';
import { TableModule } from 'primeng/table';

import { Customer } from '../services/customer.service';
import {
  customerStatus as deriveCustomerStatus,
  customerStatusClass as deriveCustomerStatusClass,
  customerStatusLabelKey as deriveCustomerStatusLabelKey,
  customerUsageLabel as deriveCustomerUsageLabel,
  customerUsagePercent as deriveCustomerUsagePercent,
} from '../utils/customer-status.util';
import { creditPolicyLabelKey } from '../utils/credit-policy.util';

@Component({
  selector: 'app-customers-table',
  standalone: true,
  imports: [
    LocaleMoneyPipe,
    CommonModule,
    PaginatorModule,
    AvatarModule,
    ButtonModule,
    CardModule,
    TagModule,
    TableModule,
    TranslocoPipe,
  ],
  templateUrl: './customers-table.component.html',
  styleUrl: './customers-table.component.scss',
})
export class CustomersTableComponent {
  @Input({ required: true }) customers: readonly Customer[] = [];
  @Input() visibleRows = 0;
  @Input() totalRows = 0;

  @Input() pageNumber = 1;
  @Input() pageSize = 20;
  @Output() pageChange = new EventEmitter<{ page: number; rows: number }>();
  onPageChange(event: { page?: number; rows?: number }): void {
    const rows = event.rows ?? this.pageSize;
    this.pageChange.emit({ page: rows !== this.pageSize ? 1 : (event.page ?? 0) + 1, rows });
  }

  @Output() openCustomerAccount = new EventEmitter<Customer>();
  @Output() openEditCustomer = new EventEmitter<Customer>();
  @Output() newTransaction = new EventEmitter<Customer>();

  readonly customerStatus = deriveCustomerStatus;
  readonly customerStatusLabelKey = deriveCustomerStatusLabelKey;
  readonly customerStatusClass = deriveCustomerStatusClass;
  readonly customerUsagePercent = deriveCustomerUsagePercent;
  readonly customerUsageLabel = deriveCustomerUsageLabel;
  readonly creditPolicyLabelKey = creditPolicyLabelKey;

  get tableCustomers(): Customer[] {
    return [...this.customers];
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
    if (words.length === 1) return words[0].substring(0, 2).toUpperCase();
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  customerAvatarColor(name: string): string {
    const colors = [
      '#b45309',
      '#0369a1',
      '#15803d',
      '#7c3aed',
      '#be185d',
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
