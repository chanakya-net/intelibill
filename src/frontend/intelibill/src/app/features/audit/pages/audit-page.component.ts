import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type {
  AuditEventDto,
  AuditSearchExportJobParameters,
  ExportJobDto,
  ExportJobState,
} from '@intelibill/api';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideDownload,
  LucideEye,
  LucideHistory,
  LucideRefreshCw,
  LucideRotateCcw,
} from '@lucide/angular';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { createExportOperationKey } from '../../../core/notifications/export-job-retry.util';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { AuditEventDetailDialogComponent } from '../components/audit-event-detail-dialog.component';
import { AuditFilterBarComponent } from '../components/audit-filter-bar.component';
import { AuditSearchJobDialogComponent } from '../components/audit-search-job-dialog.component';
import { AuditFacade } from '../state/audit.facade';
import {
  auditActionKey,
  auditActorKindKey,
  auditActorRoleKey,
  auditCategoryKey,
  auditCategoryTone,
  auditEntityTypeKey,
  toAuditSummaryPreview,
  type AuditSummaryPreviewItem,
} from '../state/audit-labels.util';
import {
  EMPTY_AUDIT_FILTERS,
  isDateRangeInverted,
  type AuditFilters,
} from '../state/audit.models';

interface AuditEventRowView {
  readonly id: string;
  readonly occurredAt: string;
  readonly action: string;
  readonly actionKey: string;
  readonly category: string;
  readonly categoryKey: string;
  readonly categoryTone: IbTagTone;
  readonly actorLabel: string;
  readonly actorLabelKey: string;
  readonly actorRole: string | null;
  readonly actorRoleKey: string;
  readonly entityType: string;
  readonly entityTypeKey: string;
  readonly entityId: string;
  readonly changesCount: number;
  readonly summaryPreview: readonly AuditSummaryPreviewItem[];
}

interface AuditSearchJobView {
  readonly job: ExportJobDto;
  readonly statusKey: string;
  readonly tone: IbTagTone;
  readonly label: string;
  readonly canDownload: boolean;
  readonly canRetry: boolean;
}

const MAX_VISIBLE_AUDIT_JOBS = 3;

const JOB_TONES: Readonly<Record<ExportJobState, IbTagTone>> = {
  Queued: 'info',
  Running: 'info',
  Completed: 'success',
  Failed: 'danger',
  Expired: 'neutral',
};

@Component({
  selector: 'app-audit-page',
  standalone: true,
  imports: [
    AuditEventDetailDialogComponent,
    AuditFilterBarComponent,
    AuditSearchJobDialogComponent,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LocaleInstantPipe,
    LucideAlertTriangle,
    LucideDownload,
    LucideEye,
    LucideHistory,
    LucideRefreshCw,
    LucideRotateCcw,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './audit-page.component.html',
  styleUrl: './audit-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditPageComponent {
  private readonly context = inject(ShopContextService);
  private readonly exportJobs = inject(ExportJobsNotificationSource);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly facade = inject(AuditFacade);

  protected readonly emptyIcon = LucideHistory.icon;
  protected readonly olderSearchOpen = signal(false);
  protected readonly olderSearchBusy = signal(false);
  protected readonly olderSearchErrorKey = signal('');

  protected readonly draftFilters = linkedSignal<AuditFilters>(() => this.facade.filters());
  protected readonly dateInvalid = computed(() =>
    isDateRangeInverted(this.draftFilters().fromDate, this.draftFilters().toDate),
  );
  protected readonly loadMoreLabelKey = computed(() =>
    this.facade.loadingMore() ? 'audit.actions.loadingMore' : 'audit.actions.loadMore',
  );
  protected readonly footerStatusKey = computed(() =>
    this.facade.nextCursor() ? 'audit.moreAvailable' : 'audit.allLoaded',
  );

  protected readonly eventRows = computed<readonly AuditEventRowView[]>(() => {
    const names = this.facade.actorNameMap();
    return this.facade.items().map((event) => toEventRow(event, names));
  });

  protected readonly auditSearchJobs = computed<readonly AuditSearchJobView[]>(() =>
    this.exportJobs
      .jobs()
      .filter((job) => job.kind === 'AuditSearch')
      .slice(0, MAX_VISIBLE_AUDIT_JOBS)
      .map(toJobView),
  );

  constructor() {
    effect(() => {
      const scope = this.context.scope();
      if (!scope?.shopId) {
        return;
      }
      untracked(() => {
        this.facade.loadActors();
        this.facade.loadEvents(EMPTY_AUDIT_FILTERS);
      });
    });
  }

  protected onDraftFiltersChange(filters: AuditFilters): void {
    this.draftFilters.set(filters);
  }

  protected applyFilters(): void {
    if (this.dateInvalid()) {
      return;
    }
    this.facade.loadEvents(this.draftFilters());
  }

  protected clearFilters(): void {
    this.draftFilters.set(EMPTY_AUDIT_FILTERS);
    this.facade.loadEvents(EMPTY_AUDIT_FILTERS);
  }

  protected reload(): void {
    if (this.dateInvalid()) {
      return;
    }
    this.facade.loadEvents(this.facade.filters());
  }

  protected loadMore(): void {
    this.facade.loadMore();
  }

  protected inspectEvent(eventId: string): void {
    this.facade.selectEvent(eventId);
  }

  protected closeDetail(): void {
    this.facade.selectEvent(null);
  }

  protected openOlderSearch(): void {
    this.olderSearchErrorKey.set('');
    this.olderSearchOpen.set(true);
  }

  protected closeOlderSearch(): void {
    if (this.olderSearchBusy()) {
      return;
    }
    this.olderSearchOpen.set(false);
    this.olderSearchErrorKey.set('');
  }

  protected startOlderSearch(parameters: AuditSearchExportJobParameters): void {
    this.olderSearchErrorKey.set('');
    this.olderSearchBusy.set(true);

    this.exportJobs
      .enqueue({
        operationKey: createExportOperationKey(),
        kind: 'AuditSearch',
        parameters,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.olderSearchBusy.set(false);
          this.olderSearchOpen.set(false);
        },
        error: (error: unknown) => {
          this.olderSearchBusy.set(false);
          const resolved = this.apiErrors.resolve(error, {
            fallbackKey: 'audit.olderSearch.submitFailed',
          });
          this.olderSearchErrorKey.set(resolved.messageKey);
        },
      });
  }

  protected downloadSearchJob(job: ExportJobDto): void {
    void this.exportJobs.downloadJob(job);
  }

  protected retrySearchJob(job: ExportJobDto): void {
    void this.exportJobs.retryJob(job);
  }
}

function toEventRow(
  event: AuditEventDto,
  actorNames: ReadonlyMap<string, string>,
): AuditEventRowView {
  const hasActorIdentity = Boolean(event.actor.userId || event.actor.deviceId);
  const actorLabel = event.actor.userId
    ? (actorNames.get(event.actor.userId) ?? event.actor.userId)
    : (event.actor.deviceId ?? event.actor.kind);
  const actorLabelKey = hasActorIdentity ? '' : auditActorKindKey(event.actor.kind);

  return {
    id: event.id,
    occurredAt: event.occurredAt,
    action: event.action,
    actionKey: auditActionKey(event.action),
    category: event.category,
    categoryKey: auditCategoryKey(event.category),
    categoryTone: auditCategoryTone(event.category),
    actorLabel,
    actorLabelKey,
    actorRole: event.actor.role,
    actorRoleKey: auditActorRoleKey(event.actor.role),
    entityType: event.entity.type,
    entityTypeKey: auditEntityTypeKey(event.entity.type),
    entityId: event.entity.id,
    changesCount: event.changes?.length ?? 0,
    summaryPreview: toAuditSummaryPreview(event.summary),
  };
}

function toJobView(job: ExportJobDto): AuditSearchJobView {
  return {
    job,
    statusKey: `notifications.export.status.${job.state}`,
    tone: JOB_TONES[job.state],
    label: job.fileName ?? job.createdAt,
    canDownload: job.state === 'Completed' && job.canDownload,
    canRetry: job.state === 'Failed',
  };
}
