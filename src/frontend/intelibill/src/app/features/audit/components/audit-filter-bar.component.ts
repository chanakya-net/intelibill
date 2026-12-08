import {
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  output,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideHistory, LucideSearch, LucideUndo2 } from '@lucide/angular';

import {
  KNOWN_AUDIT_ACTION_OPTIONS,
  KNOWN_AUDIT_ENTITY_TYPE_OPTIONS,
} from '../state/audit-labels.util';
import {
  isDateOutsideSearchWindow,
  type AuditActorOption,
  type AuditFilters,
} from '../state/audit.models';

@Component({
  selector: 'app-audit-filter-bar',
  standalone: true,
  imports: [
    FormsModule,
    IbButtonDirective,
    LucideHistory,
    LucideSearch,
    LucideUndo2,
    TranslocoPipe,
  ],
  templateUrl: './audit-filter-bar.component.html',
  styleUrl: './audit-filter-bar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditFilterBarComponent {
  readonly filters = input.required<AuditFilters>();
  readonly actors = input<readonly AuditActorOption[]>([]);
  readonly searchWindowDays = input.required<number>();
  readonly busy = input(false);

  readonly filtersChange = output<AuditFilters>();
  readonly submitSearch = output<void>();
  readonly clearFilters = output<void>();
  readonly openOlderSearch = output<void>();

  protected readonly actionOptions = KNOWN_AUDIT_ACTION_OPTIONS;
  protected readonly entityTypeOptions = KNOWN_AUDIT_ENTITY_TYPE_OPTIONS;

  protected readonly hasActiveFilters = computed(() => {
    const current = this.filters();
    return Boolean(
      current.fromDate ||
        current.toDate ||
        current.action ||
        current.entityType ||
        current.entityId ||
        current.actorUserId,
    );
  });

  protected readonly outsideSearchWindow = computed(() =>
    isDateOutsideSearchWindow(this.filters().fromDate, this.searchWindowDays()),
  );

  protected patchFilter(patch: Partial<AuditFilters>): void {
    this.filtersChange.emit({ ...this.filters(), ...patch });
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.submitSearch.emit();
  }
}
