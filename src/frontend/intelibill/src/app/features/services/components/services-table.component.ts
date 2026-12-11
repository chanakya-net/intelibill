import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbPaginationComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { LucideBan, LucideCheck, LucidePencil, LucideWrench } from '@lucide/angular';

import type { Service } from '../services/service.models';

@Component({
  selector: 'app-services-table',
  standalone: true,
  imports: [
    DecimalPipe,
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LucideBan,
    LucideCheck,
    LucidePencil,
    LucideWrench,
    TranslocoPipe,
  ],
  templateUrl: './services-table.component.html',
  styleUrl: './services-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServicesTableComponent {
  @Input({ required: true }) services: readonly Service[] = [];
  @Input() canManageServices = false;
  @Input() isSubmitting = false;
  @Input() pageNumber = 1;
  @Input() pageSize = 20;
  @Input() totalCount = 0;
  @Input() footerStart = 0;
  @Input() footerEnd = 0;

  @Output() readonly editService = new EventEmitter<Service>();
  @Output() readonly toggleService = new EventEmitter<Service>();
  @Output() readonly pageChange = new EventEmitter<{ page: number; rows: number }>();

  get tableServices(): Service[] {
    return [...this.services];
  }

  onEditService(service: Service): void {
    this.editService.emit(service);
  }

  onToggleService(service: Service): void {
    this.toggleService.emit(service);
  }

  onPaginationChange(nextPage: number): void {
    this.pageChange.emit({ page: nextPage, rows: this.pageSize });
  }

  onPageChange(event: { page?: number; rows?: number }): void {
    const rows = event.rows ?? this.pageSize;
    const isPageSizeChange = rows !== this.pageSize;
    const page = isPageSizeChange ? 1 : (event.page ?? 0) + 1;
    this.pageChange.emit({ page, rows });
  }

  statusTone(isActive: boolean): IbTagTone {
    return isActive ? 'success' : 'danger';
  }

  taxModeLabelKey(isIncluded: boolean): string {
    return isIncluded ? 'services.taxIncluded' : 'services.taxExcluded';
  }
}
