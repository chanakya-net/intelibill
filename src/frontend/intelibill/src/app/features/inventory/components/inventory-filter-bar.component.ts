import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  EventEmitter,
  Input,
  Output,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbKbdComponent } from '@intelibill/ui';
import { LucideSearch, LucideX } from '@lucide/angular';

import type { ItemCatalogStatusFilter } from '../services/inventory.models';

interface StatusOption {
  readonly label: string;
  readonly value: ItemCatalogStatusFilter;
}

@Component({
  selector: 'app-inventory-filter-bar',
  standalone: true,
  imports: [FormsModule, IbKbdComponent, LucideSearch, LucideX, TranslocoPipe],
  templateUrl: './inventory-filter-bar.component.html',
  styleUrl: './inventory-filter-bar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InventoryFilterBarComponent {
  readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) statusFilter: ItemCatalogStatusFilter = 'all';

  @Output() searchValueChange = new EventEmitter<string>();
  @Output() statusFilterChange = new EventEmitter<ItemCatalogStatusFilter>();

  readonly statusOptions: readonly StatusOption[] = [
    { label: 'common.all', value: 'all' },
    { label: 'inventory.active', value: 'active' },
    { label: 'inventory.inactive', value: 'inactive' },
    { label: 'inventory.inStock', value: 'inStock' },
    { label: 'inventory.reorder', value: 'runningLow' },
    { label: 'inventory.outOfStock', value: 'critical' },
  ];

  focusSearch(): void {
    this.searchInput()?.nativeElement.focus();
  }

  onSearchInput(event: Event): void {
    const target = event.target as HTMLInputElement | null;
    this.onSearchChange(target?.value ?? '');
  }

  onSearchChange(value: string): void {
    this.searchValueChange.emit(value);
  }

  onStatusChange(statusFilter: ItemCatalogStatusFilter): void {
    this.statusFilterChange.emit(statusFilter);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }
}
