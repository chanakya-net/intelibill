import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSearch, LucideX } from '@lucide/angular';

type SupplierStatusFilter = 'all' | 'active' | 'inactive';

interface StatusOption {
  readonly label: string;
  readonly value: SupplierStatusFilter;
}

@Component({
  selector: 'app-suppliers-filter-bar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoPipe, IbKbdComponent, LucideSearch, LucideX],
  templateUrl: './suppliers-filter-bar.component.html',
  styleUrl: './suppliers-filter-bar.component.scss',
})
export class SuppliersFilterBarComponent {
  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) statusFilter: SupplierStatusFilter = 'all';

  @Output() readonly searchValueChange = new EventEmitter<string>();
  @Output() readonly statusFilterChange = new EventEmitter<SupplierStatusFilter>();

  readonly statusOptions: StatusOption[] = [
    { label: 'common.all', value: 'all' },
    { label: 'suppliers.active', value: 'active' },
    { label: 'suppliers.inactive', value: 'inactive' },
  ];

  onSearchInput(event: Event): void {
    const input = event.target as HTMLInputElement | null;
    if (input) {
      this.onSearchChange(input.value);
    }
  }

  onSearchChange(value: string): void {
    this.searchValueChange.emit(value);
  }

  onStatusSelect(event: Event): void {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      this.onStatusChange(select.value as SupplierStatusFilter);
    }
  }

  onStatusChange(statusFilter: SupplierStatusFilter): void {
    this.statusFilterChange.emit(statusFilter);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }
}
