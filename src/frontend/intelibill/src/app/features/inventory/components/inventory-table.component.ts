import { DecimalPipe } from '@angular/common';
import {
  type OnChanges,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbPaginationComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { LucidePencil, LucidePrinter } from '@lucide/angular';

import type { Item } from '../services/inventory.models';

@Component({
  selector: 'app-inventory-table',
  standalone: true,
  imports: [
    DecimalPipe,
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LucidePencil,
    LucidePrinter,
    TranslocoPipe,
  ],
  templateUrl: './inventory-table.component.html',
  styleUrl: './inventory-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InventoryTableComponent implements OnChanges {
  @Input({ required: true }) items: readonly Item[] = [];
  @Input() canManageInventory = false;
  @Input() isSubmitting = false;
  @Input() pageNumber = 1;
  @Input() pageSize = 20;
  @Input() totalCount = 0;
  @Input() footerStart = 0;
  @Input() footerEnd = 0;
  @Input() selectedItems: readonly Item[] = [];

  @Output() readonly selectedItemsChange = new EventEmitter<readonly Item[]>();
  @Output() readonly printLabelRequested = new EventEmitter<Item>();
  @Output() readonly selectItem = new EventEmitter<Item>();
  @Output() readonly editItem = new EventEmitter<Item>();
  @Output() readonly pageChange = new EventEmitter<{ page: number; rows: number }>();

  selected = new Set<string>();

  get tableItems(): Item[] {
    return [...this.items];
  }

  get allPageSelected(): boolean {
    return this.items.length > 0 && this.items.every((item) => this.selected.has(item.id));
  }

  get somePageSelected(): boolean {
    return (
      this.items.some((item) => this.selected.has(item.id)) && !this.allPageSelected
    );
  }

  ngOnChanges(): void {
    this.selected = new Set((this.selectedItems ?? []).map((item) => item.id));
  }

  onOpenItem(item: Item): void {
    this.selectItem.emit(item);
  }

  onEditItem(item: Item): void {
    this.editItem.emit(item);
  }

  onPrintLabel(item: Item): void {
    this.printLabelRequested.emit(item);
  }

  onSelectionChange(nextSelection: readonly Item[]): void {
    this.selected = new Set((nextSelection ?? []).map((item) => item.id));
    this.selectedItems = [...(nextSelection ?? [])];
    this.selectedItemsChange.emit([...nextSelection]);
  }

  toggleSelectAll(): void {
    if (this.allPageSelected) {
      const pageIds = new Set(this.items.map((item) => item.id));
      const remaining = (this.selectedItems ?? []).filter((item) => !pageIds.has(item.id));
      this.onSelectionChange(remaining);
      return;
    }

    const byId = new Map<string, Item>();
    for (const item of this.selectedItems ?? []) {
      byId.set(item.id, item);
    }
    for (const item of this.items) {
      byId.set(item.id, item);
    }
    this.onSelectionChange(Array.from(byId.values()));
  }

  toggleSelection(item: Item): void {
    const next = new Set(this.selected);
    if (next.has(item.id)) {
      next.delete(item.id);
    } else {
      next.add(item.id);
    }
    this.selected = next;

    const selectedItems = (this.selectedItems ?? []).filter((existing) => next.has(existing.id));
    const alreadySelectedIds = new Set(selectedItems.map((existing) => existing.id));
    const missing = this.items.filter(
      (candidate) => next.has(candidate.id) && !alreadySelectedIds.has(candidate.id),
    );
    this.selectedItemsChange.emit([...selectedItems, ...missing]);
  }

  isSelected(item: Item): boolean {
    return this.selected.has(item.id);
  }

  onPaginationChange(nextPage: number): void {
    this.pageChange.emit({ page: nextPage, rows: this.pageSize });
  }

  onPageChange(event: { first?: number; page?: number; rows?: number }): void {
    const rows = event.rows ?? this.pageSize;
    const isPageSizeChange = rows !== this.pageSize;
    const first = event.first ?? (event.page ?? 0) * rows;
    const page = isPageSizeChange ? 1 : Math.floor(first / rows) + 1;
    this.pageChange.emit({ page, rows });
  }

  stockStatusTone(status: Item['stockStatus']): IbTagTone {
    if (status === 'inactive') {
      return 'neutral';
    }
    if (status === 'critical') {
      return 'danger';
    }
    if (status === 'runningLow') {
      return 'warn';
    }
    return 'success';
  }

  stockTone(stock: number): IbTagTone {
    if (stock <= 5) {
      return 'danger';
    }
    if (stock < 50) {
      return 'warn';
    }
    return 'success';
  }

  productInitials(name: string): string {
    const words = name.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].substring(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  productAvatarColor(name: string): string {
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
    for (let i = 0; i < name.length; i++) {
      hash = name.charCodeAt(i) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }

  stockStatusLabelKey(stockStatus: Item['stockStatus']): string {
    if (stockStatus === 'inactive') {
      return 'inventory.inactive';
    }
    if (stockStatus === 'runningLow') {
      return 'inventory.reorder';
    }
    if (stockStatus === 'critical') {
      return 'inventory.outOfStock';
    }
    return 'inventory.inStock';
  }
}
