import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, type IbRecordChoice } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideHistory, LucideSearch, LucideUndo2 } from '@lucide/angular';
import { map } from 'rxjs';

import {
  KNOWN_AUDIT_ACTION_OPTIONS,
  KNOWN_AUDIT_ENTITY_TYPE_OPTIONS,
  type AuditLabelOption,
} from '../state/audit-labels.util';
import {
  isDateOutsideSearchWindow,
  type AuditActorOption,
  type AuditFilters,
} from '../state/audit.models';
import { AuditFilterComboboxComponent } from './audit-filter-combobox.component';

@Component({
  selector: 'app-audit-filter-bar',
  standalone: true,
  imports: [
    AuditFilterComboboxComponent,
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
  private readonly transloco = inject(TranslocoService);

  readonly filters = input.required<AuditFilters>();
  readonly actors = input<readonly AuditActorOption[]>([]);
  readonly searchWindowDays = input.required<number>();
  readonly busy = input(false);

  readonly filtersChange = output<AuditFilters>();
  readonly submitSearch = output<void>();
  readonly clearFilters = output<void>();
  readonly openOlderSearch = output<void>();

  protected readonly actorOptions = computed<readonly IbRecordChoice[]>(() =>
    this.actors().map(({ userId, displayName }) => ({ id: userId, label: displayName })),
  );
  protected readonly actionOptions = this.localizeOptions(KNOWN_AUDIT_ACTION_OPTIONS);
  protected readonly entityTypeOptions = this.localizeOptions(KNOWN_AUDIT_ENTITY_TYPE_OPTIONS);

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

  private localizeOptions(options: readonly AuditLabelOption[]) {
    return toSignal(
      this.transloco.selectTranslate<string[]>(options.map(({ labelKey }) => labelKey)).pipe(
        map((labels) => options.map(({ value }, index) => ({ id: value, label: labels[index] }))),
      ),
      { initialValue: [] },
    );
  }
}
