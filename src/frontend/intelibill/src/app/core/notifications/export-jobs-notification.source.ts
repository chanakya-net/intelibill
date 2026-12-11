import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { CreateExportJobRequest, ExportJobDto, ExportJobState } from '@intelibill/api';
import { IbToastService } from '@intelibill/ui';
import { TranslocoService } from '@jsverse/transloco';
import { type Observable, type Subscription, firstValueFrom, tap, throwError } from 'rxjs';

import { BlobDownloadService } from '../../shared/utils/blob-download.service';
import { readBlobProblem } from '../../shared/utils/blob-problem.util';
import { AuthService } from '../auth/auth.service';
import { ScopeMismatchError, isScopeChangeError } from '../context/scoped-request';
import { ShopContextService } from '../context/shop-context.service';
import type { ScopeOwner } from '../context/shop-scope';
import { ApiErrorMessageService } from '../i18n/api-error-message.service';
import { ShopPermissionsService } from '../layout/shop-permissions.service';
import { ShopUpdatesSignalRService } from '../services/shop-updates-signalr.service';
import { EXPORT_JOB_KIND_TITLE_KEYS, mapExportJobToNotification } from './export-job-notification.mapper';
import { buildRetryRequest } from './export-job-retry.util';
import { ExportJobsService } from './export-jobs.service';
import type {
  ExportNotificationItem,
  NotificationItem,
  NotificationSource,
} from './notification.models';

@Injectable({ providedIn: 'root' })
export class ExportJobsNotificationSource implements NotificationSource {
  private readonly auth = inject(AuthService);
  private readonly context = inject(ShopContextService);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly api = inject(ExportJobsService);
  private readonly updates = inject(ShopUpdatesSignalRService);
  private readonly downloads = inject(BlobDownloadService);
  private readonly toast = inject(IbToastService);
  private readonly transloco = inject(TranslocoService);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly destroyRef = inject(DestroyRef);

  readonly category = 'export' as const;

  private readonly jobsSignal = signal<readonly ExportJobDto[]>([]);
  private readonly loadingSignal = signal(false);
  private readonly errorKeySignal = signal('');
  private readonly downloadingIds = signal<ReadonlySet<string>>(new Set());
  private readonly retryingIds = signal<ReadonlySet<string>>(new Set());
  private readonly knownStates = new Map<string, ExportJobState>();
  private pendingLoad?: Subscription;
  // Bumped only when the user/shop scope is reset; in-flight downloads, retries and enqueues compare it.
  private generation = 0;
  // Orders list loads separately so a realtime refresh never invalidates in-flight user actions.
  private loadSequence = 0;
  // Scope whose list has loaded successfully; terminal-transition toasts need this baseline.
  private baselineKey: string | null = null;

  private readonly targetKey = computed(() => {
    const owner = this.activeOwner();
    if (!owner || !this.permissions.isOwnerOrManagerOfActiveShop()) {
      return null;
    }
    return `${owner.userId}|${owner.shopId}`;
  });

  readonly jobs = this.jobsSignal.asReadonly();
  readonly loading = this.loadingSignal.asReadonly();
  readonly errorKey = this.errorKeySignal.asReadonly();

  readonly items = computed<readonly ExportNotificationItem[]>(() => {
    const downloading = this.downloadingIds();
    const retrying = this.retryingIds();
    return this.jobsSignal().map((job) =>
      mapExportJobToNotification(
        job,
        downloading.has(job.id),
        retrying.has(job.id),
        (code) => this.resolveJobErrorKey(code),
      ),
    );
  });

  constructor() {
    effect(() => {
      const key = this.targetKey();
      untracked(() => this.resetAndLoad(key));
    });

    this.updates.exportJobCompleted$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refreshFromRealtime());

    this.updates.reconnected$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refreshFromRealtime());

    const releaseDetach = this.context.onDetach?.(() => this.clearMemory());
    this.destroyRef.onDestroy(() => {
      releaseDetach?.();
      this.clearMemory();
    });
  }

  refresh(): void {
    const key = this.targetKey();
    if (!key) {
      return;
    }
    this.loadJobs(key, 'initial');
  }

  enqueue(request: CreateExportJobRequest, explicitOwner?: ScopeOwner): Observable<ExportJobDto> {
    const owner = explicitOwner ?? this.activeOwner();
    if (!owner) {
      return throwError(() => new ScopeMismatchError());
    }

    const generation = this.generation;
    return this.api.create(owner, request).pipe(
      tap((job) => {
        if (generation !== this.generation || this.activeOwner()?.shopId !== owner.shopId) {
          return;
        }
        this.recordQueuedJob(job);
        this.toast.show(
          'info',
          this.transloco.translate('notifications.toast.exportStartedTitle'),
          this.transloco.translate('notifications.toast.exportStartedDetail'),
        );
      }),
    );
  }

  recordQueuedJob(job: ExportJobDto): void {
    this.knownStates.set(job.id, job.state);
    this.jobsSignal.update((current) => [job, ...current.filter((item) => item.id !== job.id)]);
  }

  async handleAction(item: NotificationItem): Promise<void> {
    if (item.category !== 'export' || !item.action) {
      return;
    }
    if (item.action.kind === 'download') {
      await this.downloadJob(item.payload);
      return;
    }
    if (item.action.kind === 'retry') {
      await this.retryJob(item.payload);
    }
  }

  async downloadJob(job: ExportJobDto): Promise<void> {
    const owner = this.activeOwner();
    if (!owner || !job.canDownload || this.downloadingIds().has(job.id)) {
      return;
    }

    const generation = this.generation;
    this.markBusy(this.downloadingIds, job.id);
    try {
      const response = await firstValueFrom(this.api.downloadFile(owner, job.id));
      if (generation !== this.generation || !response.body) {
        return;
      }
      const filename = this.api.extractFilename(response, job.fileName);
      this.downloads.download(response.body, filename);
    } catch (error: unknown) {
      if (generation !== this.generation || isScopeChangeError(error)) {
        return;
      }
      const problem = await readBlobProblem(error);
      const { messageKey } = this.apiErrors.resolve(problem, {
        fallbackKey: 'notifications.export.errors.downloadFailed',
      });
      this.toast.show(
        'danger',
        this.transloco.translate('notifications.toast.downloadFailedTitle'),
        this.transloco.translate(messageKey),
      );
    } finally {
      this.clearBusy(this.downloadingIds, job.id);
    }
  }

  async retryJob(job: ExportJobDto): Promise<void> {
    const owner = this.activeOwner();
    if (!owner || job.state !== 'Failed' || this.retryingIds().has(job.id)) {
      return;
    }

    const request = buildRetryRequest(job);
    if (!request) {
      return;
    }

    const generation = this.generation;
    this.markBusy(this.retryingIds, job.id);
    try {
      await firstValueFrom(this.enqueue(request, owner));
    } catch (error: unknown) {
      if (generation !== this.generation || isScopeChangeError(error)) {
        return;
      }
      const { messageKey } = this.apiErrors.resolve(error, {
        fallbackKey: 'notifications.export.errors.retryFailed',
      });
      this.toast.show(
        'danger',
        this.transloco.translate('notifications.toast.exportFailedTitle'),
        this.transloco.translate(messageKey),
      );
    } finally {
      this.clearBusy(this.retryingIds, job.id);
    }
  }

  private refreshFromRealtime(): void {
    const key = this.targetKey();
    if (!key) {
      return;
    }
    this.loadJobs(key, 'realtime');
  }

  private resetAndLoad(key: string | null): void {
    this.clearMemory();
    if (!key) {
      return;
    }
    this.loadJobs(key, 'initial');
  }

  private clearMemory(): void {
    this.generation += 1;
    this.pendingLoad?.unsubscribe();
    this.pendingLoad = undefined;
    this.knownStates.clear();
    this.baselineKey = null;
    this.jobsSignal.set([]);
    this.loadingSignal.set(false);
    this.errorKeySignal.set('');
    this.downloadingIds.set(new Set());
    this.retryingIds.set(new Set());
  }

  private loadJobs(key: string, mode: 'initial' | 'realtime'): void {
    const owner = this.activeOwner();
    if (!owner) {
      return;
    }

    this.pendingLoad?.unsubscribe();
    const generation = this.generation;
    const sequence = ++this.loadSequence;
    const isCurrent = () =>
      sequence === this.loadSequence && generation === this.generation && this.targetKey() === key;
    if (mode === 'initial') {
      this.loadingSignal.set(true);
    }
    this.errorKeySignal.set('');

    this.pendingLoad = this.api
      .list(owner)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          if (!isCurrent()) {
            return;
          }
          const items = response?.items ?? [];
          if (mode === 'realtime' && this.baselineKey === key) {
            this.notifyTerminalTransitions(items, owner.userId);
          }
          this.baselineKey = key;
          this.syncKnownStates(items);
          this.jobsSignal.set(items);
          this.loadingSignal.set(false);
        },
        error: (error: unknown) => {
          if (!isCurrent()) {
            return;
          }
          this.loadingSignal.set(false);
          if (error instanceof HttpErrorResponse && error.status === 403) {
            this.jobsSignal.set([]);
            this.errorKeySignal.set('');
            return;
          }
          if (!isScopeChangeError(error)) {
            this.errorKeySignal.set('notifications.errors.loadFailed');
          }
        },
      });
  }

  private notifyTerminalTransitions(items: readonly ExportJobDto[], currentUserId: string): void {
    for (const job of items) {
      const previous = this.knownStates.get(job.id);
      const transitioned = previous !== undefined && previous !== job.state;
      const newlyCompleted = previous === undefined && (job.state === 'Completed' || job.state === 'Failed');
      if ((!transitioned && !newlyCompleted) || job.requestedBy !== currentUserId) {
        continue;
      }

      if (job.state === 'Completed') {
        this.showCompletedToast(job);
      } else if (job.state === 'Failed') {
        this.showFailedToast(job);
      }
    }
  }

  private showCompletedToast(job: ExportJobDto): void {
    const label = this.transloco.translate(EXPORT_JOB_KIND_TITLE_KEYS[job.kind]);
    const detail = job.fileName
      ? this.transloco.translate('notifications.toast.exportReadyFile', { fileName: job.fileName })
      : this.transloco.translate('notifications.toast.exportReadyDetail', { name: label });

    const action = job.canDownload
      ? {
          label: this.transloco.translate('notifications.actions.download'),
          onClick: () => void this.downloadJob(job),
        }
      : undefined;

    this.toast.show(
      'success',
      this.transloco.translate('notifications.toast.exportReadyTitle'),
      detail,
      8000,
      action,
    );
  }

  private showFailedToast(job: ExportJobDto): void {
    const reasonKey = this.resolveJobErrorKey(job.errorCode);
    this.toast.show(
      'danger',
      this.transloco.translate('notifications.toast.exportFailedTitle'),
      this.transloco.translate(reasonKey),
      6000,
    );
  }

  private syncKnownStates(items: readonly ExportJobDto[]): void {
    this.knownStates.clear();
    for (const job of items) {
      this.knownStates.set(job.id, job.state);
    }
  }

  private resolveJobErrorKey(errorCode: string | null): string {
    if (!errorCode) {
      return 'notifications.export.detail.failed';
    }
    return this.apiErrors.resolve(
      { code: errorCode },
      { fallbackKey: 'notifications.export.detail.failed' },
    ).messageKey;
  }

  private activeOwner(): ScopeOwner | null {
    const session = this.auth.session();
    if (!session?.activeShopId || this.context.transitioning() || this.context.dataRestricted()) {
      return null;
    }
    return { userId: session.user.id, shopId: session.activeShopId };
  }

  private markBusy(target: ReturnType<typeof signal<ReadonlySet<string>>>, id: string): void {
    target.update((current) => {
      const next = new Set(current);
      next.add(id);
      return next;
    });
  }

  private clearBusy(target: ReturnType<typeof signal<ReadonlySet<string>>>, id: string): void {
    target.update((current) => {
      const next = new Set(current);
      next.delete(id);
      return next;
    });
  }
}
