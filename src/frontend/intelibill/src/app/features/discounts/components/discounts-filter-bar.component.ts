import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideSearch, LucideX } from '@lucide/angular';

import type { DiscountRuleType } from '../services/discount.service';

export type DiscountStatusFilter = 'active' | 'disabled' | 'expired' | 'all';
export type DiscountSortOption = 'created_desc' | 'created_asc' | 'name_asc' | 'name_desc';

interface SelectOption<T> {
  readonly label: string;
  readonly value: T;
}

@Component({
  selector: 'app-discounts-filter-bar',
  standalone: true,
  imports: [IbKbdComponent, LucideSearch, LucideX, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './discounts-filter-bar.component.html',
  styleUrl: './discounts-filter-bar.component.scss',
})
export class DiscountsFilterBarComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');
  private readonly activeLanguage = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) statusFilter: DiscountStatusFilter = 'active';
  @Input({ required: true }) ruleTypeFilter: DiscountRuleType | '' = '';
  @Input({ required: true }) sortValue: DiscountSortOption = 'created_desc';

  @Output() readonly searchValueChange = new EventEmitter<string>();
  @Output() readonly statusFilterChange = new EventEmitter<DiscountStatusFilter>();
  @Output() readonly ruleTypeFilterChange = new EventEmitter<DiscountRuleType | ''>();
  @Output() readonly sortValueChange = new EventEmitter<DiscountSortOption>();

  private readonly statusOptionKeys: SelectOption<DiscountStatusFilter>[] = [
    { label: 'discounts.filters.status.active', value: 'active' },
    { label: 'discounts.filters.status.disabled', value: 'disabled' },
    { label: 'discounts.filters.status.expired', value: 'expired' },
    { label: 'discounts.filters.status.all', value: 'all' },
  ];

  private readonly ruleTypeOptionKeys: SelectOption<DiscountRuleType | ''>[] = [
    { label: 'discounts.filters.type.all', value: '' },
    { label: 'discounts.ruleType.BatchPercentage', value: 'BatchPercentage' },
    { label: 'discounts.ruleType.SalePercentage', value: 'SalePercentage' },
    { label: 'discounts.ruleType.SaleThresholdPercentage', value: 'SaleThresholdPercentage' },
  ];

  private readonly sortOptionKeys: SelectOption<DiscountSortOption>[] = [
    { label: 'discounts.filters.sort.createdDesc', value: 'created_desc' },
    { label: 'discounts.filters.sort.createdAsc', value: 'created_asc' },
    { label: 'discounts.filters.sort.nameAsc', value: 'name_asc' },
    { label: 'discounts.filters.sort.nameDesc', value: 'name_desc' },
  ];

  readonly statusOptions = computed(() => this.translateOptions(this.statusOptionKeys));
  readonly ruleTypeOptions = computed(() => this.translateOptions(this.ruleTypeOptionKeys));
  readonly sortOptions = computed(() => this.translateOptions(this.sortOptionKeys));

  focusSearch(): void {
    this.searchInput()?.nativeElement.focus();
  }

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
      this.onStatusChange(select.value as DiscountStatusFilter);
    }
  }

  onStatusChange(value: DiscountStatusFilter): void {
    this.statusFilterChange.emit(value);
  }

  onRuleTypeSelect(event: Event): void {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      this.onRuleTypeChange(select.value as DiscountRuleType | '');
    }
  }

  onRuleTypeChange(value: DiscountRuleType | ''): void {
    this.ruleTypeFilterChange.emit(value);
  }

  onSortSelect(event: Event): void {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      this.onSortChange(select.value as DiscountSortOption);
    }
  }

  onSortChange(value: DiscountSortOption): void {
    this.sortValueChange.emit(value);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }

  private translateOptions<T>(options: readonly SelectOption<T>[]): SelectOption<T>[] {
    this.activeLanguage();
    return options.map((option) => ({
      ...option,
      label: this.transloco.translate(option.label),
    }));
  }
}
