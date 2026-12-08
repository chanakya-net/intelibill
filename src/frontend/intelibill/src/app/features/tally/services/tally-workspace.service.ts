import { DestroyRef, Injectable, computed, inject, linkedSignal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { CreateExportJobRequest } from '@intelibill/api';
import { firstValueFrom, type Observable } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService, type LocalizedError } from '../../../core/i18n/api-error-message.service';
import { createExportOperationKey } from '../../../core/notifications/export-job-retry.util';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { ShopUpdatesSignalRService } from '../../../core/services/shop-updates-signalr.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import type {
  TallyBatch, TallyBatchRequest, TallyDownload, TallyGeneratedDownload, TallyMappingUpdate, TallyProfile,
  TallyProfileUpdate,
} from '../models/tally.models';
import { readBlobProblem } from '../../../shared/utils/blob-problem.util';
import { TALLY_ERROR_KEYS } from './tally-errors';
import { TallyExportService } from './tally-export.service';
import { TallyProfileService } from './tally-profile.service';

export type TallyTab = 'export' | 'history' | 'settings';

interface TallyOperationState {
  readonly busy: boolean;
  readonly error: LocalizedError | null;
  readonly success: 'profile' | 'mappings' | null;
  readonly summary: Omit<TallyGeneratedDownload, 'blob'> | null;
}

const IDLE: TallyOperationState = { busy: false, error: null, success: null, summary: null };

@Injectable()
export class TallyWorkspaceService {
  private readonly shop = inject(ShopContextService);
  private readonly profileApi = inject(TallyProfileService);
  private readonly exports = inject(TallyExportService);
  private readonly exportJobs = inject(ExportJobsNotificationSource);
  private readonly updates = inject(ShopUpdatesSignalRService);
  private readonly files = inject(BlobDownloadService);
  private readonly errors = inject(ApiErrorMessageService);
  private readonly destroy = inject(DestroyRef);

  readonly scope = computed(() => {
    const owner = this.shop.scope();
    return owner?.shopId && !this.shop.dataRestricted() ? owner : undefined;
  });
  readonly activeTab = linkedSignal<ShopScope | undefined, TallyTab>({ source: this.scope, computation: () => 'export' });
  readonly operation = linkedSignal({ source: this.scope, computation: () => IDLE });
  readonly profile = rxResource({ params: this.scope, stream: ({ params }) => this.profileApi.get(params) });
  readonly mappingSources = rxResource({
    params: () => this.activeTab() === 'settings' ? this.scope() : undefined,
    stream: ({ params }) => this.profileApi.mappingSources(params),
  });

  private readonly cursors = linkedSignal<ShopScope | undefined, readonly (string | null)[]>({
    source: this.scope,
    computation: () => [null],
  });
  readonly canGoBack = computed(() => this.cursors().length > 1);
  readonly history = rxResource({
    params: () => {
      const owner = this.scope();
      if (!owner || this.activeTab() !== 'history') return undefined;
      return { owner, cursor: this.cursors().at(-1) ?? null };
    },
    stream: ({ params }) => this.exports.history(params.owner, params.cursor),
  });

  constructor() {
    this.updates.exportJobCompleted$
      ?.pipe(takeUntilDestroyed(this.destroy))
      .subscribe(() => {
        if (this.activeTab() === 'history') {
          this.history.reload();
        }
      });
  }

  selectTab(tab: TallyTab): void {
    if (tab === this.activeTab() || this.operation().busy) return;
    this.operation.update(current => ({ ...current, error: null, success: null }));
    this.activeTab.set(tab);
  }

  previousPage(): void {
    if (!this.canGoBack()) return;
    this.cursors.update(cursors => cursors.slice(0, -1));
  }

  nextPage(): void {
    const next = this.history.hasValue() ? this.history.value().nextCursor : null;
    if (next) this.cursors.update(cursors => [...cursors, next]);
  }

  async export(request: TallyBatchRequest): Promise<void> {
    await this.enqueueExport({
      operationKey: createExportOperationKey(),
      kind: 'TallyBatch',
      parameters: {
        from: request.from,
        to: request.to,
        scope: request.scope,
        mode: request.mode,
      },
    });
  }

  async exportWithoutTracking(request: TallyBatchRequest): Promise<void> {
    await this.enqueueExport({
      operationKey: createExportOperationKey(),
      kind: 'Tally',
      parameters: {
        from: request.from,
        to: request.to,
        scope: request.scope,
      },
    });
  }

  async openingBalances(asOf: string): Promise<void> {
    await this.enqueueExport({
      operationKey: createExportOperationKey(),
      kind: 'TallyOpeningBalances',
      parameters: { asOf },
    });
  }

  async redownload(batch: TallyBatch): Promise<void> {
    if (!batch.canDownload) return;
    await this.run(
      owner => this.exports.batchFile(owner, batch.id, batch.fileName),
      file => this.download(file),
    );
  }

  async saveProfile(request: TallyProfileUpdate): Promise<void> {
    await this.run(owner => this.profileApi.save(owner, request), profile => this.applyProfile(profile, 'profile'));
  }

  async saveMappings(request: TallyMappingUpdate): Promise<void> {
    await this.run(owner => this.profileApi.saveMappings(owner, request), profile => this.applyProfile(profile, 'mappings'));
  }

  reloadProfile(): void {
    this.operation.update(current => ({ ...current, error: null, success: null }));
    this.profile.reload();
  }

  errorFor(problem: unknown): LocalizedError | null {
    if (!problem) return null;
    return this.errors.resolve(problem, { codeMap: TALLY_ERROR_KEYS, fallbackKey: 'tally.errors.requestFailed' });
  }

  private async enqueueExport(request: CreateExportJobRequest): Promise<void> {
    await this.run(
      (owner) => this.exportJobs.enqueue(request, owner),
      () => {
        this.cursors.set([null]);
        this.operation.update((current) => ({ ...current, summary: null }));
      },
    );
  }

  private download({ blob, fileName }: TallyDownload): void {
    this.files.download(blob, fileName);
  }

  private applyProfile(profile: TallyProfile, success: 'profile' | 'mappings'): void {
    this.profile.set(profile);
    this.operation.update(current => ({ ...current, success }));
  }

  private async run<T>(request: (owner: ShopScope) => Observable<T>, apply: (result: T) => void): Promise<void> {
    const owner = this.scope();
    if (!owner || this.operation().busy) return;
    this.operation.update(current => ({ ...current, busy: true, error: null, success: null }));
    try {
      const result = await firstValueFrom(request(owner).pipe(takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed && this.scope() === owner) apply(result);
    } catch (problem) {
      const error = this.errorFor(await readBlobProblem(problem));
      if (!this.destroy.destroyed && this.scope() === owner) this.operation.update(current => ({ ...current, error }));
    } finally {
      if (!this.destroy.destroyed && this.scope() === owner) this.operation.update(current => ({ ...current, busy: false }));
    }
  }
}
