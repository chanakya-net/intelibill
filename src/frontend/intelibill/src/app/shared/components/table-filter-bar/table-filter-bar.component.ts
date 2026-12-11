import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective } from '@intelibill/ui';
import { LucideFunnelX, LucideSearch, LucideX } from '@lucide/angular';

export interface FilterableTable {
  filterGlobal(value: string, matchMode: string): void;
  clear(): void;
}

@Component({
  selector: 'app-table-filter-bar',
  standalone: true,
  imports: [
    FormsModule,
    IbButtonDirective,
    LucideFunnelX,
    LucideSearch,
    LucideX,
    TranslocoPipe,
  ],
  templateUrl: './table-filter-bar.component.html',
  styleUrl: './table-filter-bar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TableFilterBarComponent {
  @Input({ required: true }) table!: FilterableTable;
  @Input() placeholder = '';
  @Input() searchValue = '';
  @Output() readonly searchValueChange = new EventEmitter<string>();

  onSearchChange(value: string): void {
    this.searchValueChange.emit(value);
    this.table.filterGlobal(value, 'contains');
  }

  onClear(): void {
    this.searchValueChange.emit('');
    this.table.clear();
  }
}
