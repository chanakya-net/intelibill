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

type CustomerStatusFilter = 'all' | 'active' | 'inactive';

interface StatusOption {
  readonly label: string;
  readonly value: CustomerStatusFilter;
}

@Component({
  selector: 'app-customers-filter-bar',
  standalone: true,
  imports: [IbKbdComponent, LucideSearch, LucideX, TranslocoPipe],
  templateUrl: './customers-filter-bar.component.html',
  styleUrl: './customers-filter-bar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomersFilterBarComponent {
  @ViewChild('searchInput') private searchInput?: ElementRef<HTMLInputElement>;

  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) statusFilter: CustomerStatusFilter = 'all';

  @Output() readonly searchValueChange = new EventEmitter<string>();
  @Output() readonly statusFilterChange = new EventEmitter<CustomerStatusFilter>();

  readonly statusOptions: StatusOption[] = [
    { label: 'common.all', value: 'all' },
    { label: 'customers.active', value: 'active' },
    { label: 'customers.inactive', value: 'inactive' },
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
    const value = (event.target as HTMLSelectElement).value as CustomerStatusFilter;
    this.onStatusChange(value);
  }

  onStatusChange(statusFilter: CustomerStatusFilter): void {
    this.statusFilterChange.emit(statusFilter);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }
}
