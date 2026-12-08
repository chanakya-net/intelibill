import {
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  linkedSignal,
  output,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { AuditSearchExportJobParameters } from '@intelibill/api';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideDownload } from '@lucide/angular';

import {
  EMPTY_AUDIT_FILTERS,
  KNOWN_AUDIT_ACTIONS,
  KNOWN_AUDIT_ENTITY_TYPES,
  MAX_AUDIT_SEARCH_RANGE_DAYS,
  buildAuditSearchParameters,
  defaultOlderSearchDates,
  isDateRangeInverted,
  isSearchRangeTooLarge,
  type AuditActorOption,
  type AuditFilters,
} from '../state/audit.models';

@Component({
  selector: 'app-audit-search-job-dialog',
  standalone: true,
  imports: [
    FormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideDownload,
    TranslocoPipe,
  ],
  templateUrl: './audit-search-job-dialog.component.html',
  styleUrl: './audit-search-job-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditSearchJobDialogComponent {
  readonly open = input(false);
  readonly initialFilters = input<AuditFilters>(EMPTY_AUDIT_FILTERS);
  readonly actors = input<readonly AuditActorOption[]>([]);
  readonly searchWindowDays = input(7);
  readonly busy = input(false);
  readonly serverErrorKey = input('');

  readonly closed = output<void>();
  readonly submitted = output<AuditSearchExportJobParameters>();

  protected readonly knownActions = KNOWN_AUDIT_ACTIONS;
  protected readonly knownEntityTypes = KNOWN_AUDIT_ENTITY_TYPES;
  protected readonly maxRangeDays = MAX_AUDIT_SEARCH_RANGE_DAYS;

  protected readonly draft = linkedSignal<AuditFilters>(() => {
    if (!this.open()) {
      return EMPTY_AUDIT_FILTERS;
    }
    const source = this.initialFilters();
    const defaults = defaultOlderSearchDates(this.searchWindowDays());
    return {
      ...source,
      fromDate: source.fromDate || defaults.fromDate,
      toDate: source.toDate || defaults.toDate,
    };
  });

  protected readonly validationKey = linkedSignal<string>(() => {
    this.open();
    return '';
  });

  protected readonly activeErrorKey = computed(
    () => this.validationKey() || this.serverErrorKey(),
  );

  protected readonly submitLabelKey = computed(() =>
    this.busy() ? 'audit.actions.startingExport' : 'audit.actions.startExport',
  );

  protected patchDraft(patch: Partial<AuditFilters>): void {
    this.validationKey.set('');
    this.draft.update((current) => ({ ...current, ...patch }));
  }

  protected onSubmit(event?: Event): void {
    event?.preventDefault();
    if (this.busy()) {
      return;
    }

    const current = this.draft();
    if (!current.fromDate || !current.toDate) {
      this.validationKey.set('audit.olderSearch.validationDatesRequired');
      return;
    }
    if (isDateRangeInverted(current.fromDate, current.toDate)) {
      this.validationKey.set('audit.olderSearch.validationDateOrder');
      return;
    }
    if (isSearchRangeTooLarge(current.fromDate, current.toDate, this.maxRangeDays)) {
      this.validationKey.set('audit.olderSearch.validationRangeTooLarge');
      return;
    }

    const parameters = buildAuditSearchParameters(current);
    if (!parameters) {
      this.validationKey.set('audit.olderSearch.validationDatesRequired');
      return;
    }
    this.submitted.emit(parameters);
  }
}
