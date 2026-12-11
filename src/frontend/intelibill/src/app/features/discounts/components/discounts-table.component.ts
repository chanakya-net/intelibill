import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { IbButtonDirective, IbEmptyStateComponent, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronLeft, LucideChevronRight, LucideTag } from '@lucide/angular';

import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import type { DiscountRuleListItemDto } from '../services/discount.service';

@Component({
  selector: 'app-discounts-table',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbTagComponent,
    LucideChevronLeft,
    LucideChevronRight,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './discounts-table.component.html',
  styleUrl: './discounts-table.component.scss',
})
export class DiscountsTableComponent {
  @Input({ required: true }) listItems: readonly DiscountRuleListItemDto[] = [];
  @Input() listLoading = false;
  @Input() selectedRuleId: string | null = null;
  @Input() totalCount = 0;
  @Input() pageNumber = 1;
  @Input() pageSize = 20;
  @Input({ required: true }) statusKey!: (item: DiscountRuleListItemDto) => string;
  @Input({ required: true }) statusSeverity!: (
    item: DiscountRuleListItemDto,
  ) => 'success' | 'secondary' | 'danger';
  @Input({ required: true }) formatDate!: (value: string | null) => string;

  @Output() readonly selectRule = new EventEmitter<string>();
  @Output() readonly pageChange = new EventEmitter<number>();

  readonly emptyIcon = LucideTag.icon;

  get showPagination(): boolean {
    return this.pageNumber > 1 || this.totalCount > this.pageSize;
  }

  statusTone(item: DiscountRuleListItemDto): IbTagTone {
    const severity = this.statusSeverity(item);
    return severity === 'secondary' ? 'neutral' : severity;
  }

  onSelectRule(ruleId: string): void {
    this.selectRule.emit(ruleId);
  }

  onPreviousPage(): void {
    if (this.pageNumber <= 1 || this.listLoading) {
      return;
    }
    this.pageChange.emit(this.pageNumber - 1);
  }

  onNextPage(): void {
    if (this.pageNumber * this.pageSize >= this.totalCount || this.listLoading) {
      return;
    }
    this.pageChange.emit(this.pageNumber + 1);
  }
}
