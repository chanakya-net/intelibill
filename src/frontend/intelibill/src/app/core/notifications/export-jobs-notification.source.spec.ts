import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { ExportJobDto } from '@intelibill/api';
import { IbToastService } from '@intelibill/ui';
import { TranslocoService } from '@jsverse/transloco';
import { Subject, firstValueFrom, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { BlobDownloadService } from '../../shared/utils/blob-download.service';
import type { AuthSession } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import { ShopContextService } from '../context/shop-context.service';
import { ApiErrorMessageService } from '../i18n/api-error-message.service';
import { ShopPermissionsService } from '../layout/shop-permissions.service';
import {
  ShopUpdatesSignalRService,
  type ShopUpdatePayload,
} from '../services/shop-updates-signalr.service';
import { ExportJobsNotificationSource } from './export-jobs-notification.source';
import { ExportJobsService } from './export-jobs.service';

function makeJob(overrides: Partial<ExportJobDto> = {}): ExportJobDto {
  return {
    id: 'job-1',
    shopId: 'shop-1',
    kind: 'Sales',
    state: 'Queued',
    operationKey: 'op-1',
    parameters: { format: 'xlsx', level: 'summary', startDate: '2026-12-01', endDate: '2026-12-08' },
    requestedBy: 'user-1',
    createdAt: '2026-12-08T10:00:00Z',
    startedAt: null,
    completedAt: null,
    expiresAt: null,
    fileName: null,
    contentType: null,
    sizeBytes: null,
    contentSha256: null,
    resultMetadata: null,
    errorCode: null,
    errorMessage: null,
    canDownload: false,
    ...overrides,
  };
}

function createSut(
  options: {
    role?: 'Owner' | 'Manager' | 'Staff';
    initialJobs?: readonly ExportJobDto[];
    initialLoadFails?: boolean;
  } = {},
) {
  const role = options.role ?? 'Owner';
  const session = createSession(role);
  const transitioning = signal(false);
  const dataRestricted = signal(false);
  const detachHooks: Array<() => void> = [];
  const exportJobCompleted$ = new Subject<ShopUpdatePayload>();
  const reconnected$ = new Subject<void>();

  const api = {
    list: vi.fn(() => of({ items: options.initialJobs ?? [], nextCursor: null })),
    create: vi.fn((_owner, request) =>
      of(makeJob({ id: 'job-new', kind: request.kind, operationKey: request.operationKey })),
    ),
    downloadFile: vi.fn(() => of(new HttpResponse({ body: new Blob(['excel']) }))),
    extractFilename: vi.fn((_res, fallback) => fallback ?? 'export.xlsx'),
  };
  if (options.initialLoadFails) {
    api.list.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
  }
  const downloads = { download: vi.fn() };
  const toast = { show: vi.fn() };
  const transloco = { translate: vi.fn((key: string) => key) };

  TestBed.configureTestingModule({
    providers: [
      ExportJobsNotificationSource,
      ApiErrorMessageService,
      ShopPermissionsService,
      { provide: AuthService, useValue: { session } },
      {
        provide: ShopContextService,
        useValue: {
          transitioning,
          dataRestricted,
          onDetach: (hook: () => void) => {
            detachHooks.push(hook);
            return () => undefined;
          },
        },
      },
      { provide: ExportJobsService, useValue: api },
      {
        provide: ShopUpdatesSignalRService,
        useValue: {
          exportJobCompleted$: exportJobCompleted$.asObservable(),
          reconnected$: reconnected$.asObservable(),
        },
      },
      { provide: BlobDownloadService, useValue: downloads },
      { provide: IbToastService, useValue: toast },
      { provide: TranslocoService, useValue: transloco },
    ],
  });

  const source = TestBed.inject(ExportJobsNotificationSource);
  TestBed.flushEffects();

  return {
    source,
    session,
    api,
    downloads,
    toast,
    exportJobCompleted$,
    reconnected$,
    triggerDetach: () => detachHooks.forEach((hook) => hook()),
  };
}

function createSession(role: 'Owner' | 'Manager' | 'Staff') {
  return signal<AuthSession | null>({
    accessToken: 'tok',
    refreshToken: 'ref',
    accessTokenExpiresAt: '2099-01-01T00:00:00Z',
    refreshTokenExpiresAt: '2099-01-02T00:00:00Z',
    rememberMe: true,
    user: {
      id: 'user-1',
      email: 'owner@test.example',
      phoneNumber: null,
      firstName: 'Owner',
      lastName: 'Test',
      language: 'en-IN',
    },
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', shopName: 'Main', role, isDefault: true, lastUsedAt: null }],
  });
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ExportJobsNotificationSource', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
  });

  it('never calls GET /api/exports/jobs and ignores SignalR events for Staff users', () => {
    const { source, api, exportJobCompleted$, reconnected$ } = createSut({ role: 'Staff' });

    expect(api.list).not.toHaveBeenCalled();
    expect(source.items()).toEqual([]);

    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-1'],
      occurredOn: '2026-12-08T10:05:00Z',
    });
    reconnected$.next();
    source.refresh();

    expect(api.list).not.toHaveBeenCalled();
    expect(source.items()).toEqual([]);
  });

  it('loads jobs once for Owner/Manager and notifies requester with a Download toast on completion push', async () => {
    const queued = makeJob({ id: 'job-1', state: 'Queued', requestedBy: 'user-1' });
    const completed = makeJob({
      id: 'job-1',
      state: 'Completed',
      requestedBy: 'user-1',
      completedAt: '2026-12-08T10:01:00Z',
      fileName: 'sales-dec.xlsx',
      canDownload: true,
    });
    const { source, api, toast, downloads, exportJobCompleted$ } = createSut({
      role: 'Owner',
      initialJobs: [queued],
    });

    expect(api.list).toHaveBeenCalledTimes(1);
    expect(source.items()[0].kind).toBe('export-queued');

    api.list.mockReturnValueOnce(of({ items: [completed], nextCursor: null }));
    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-1'],
      occurredOn: '2026-12-08T10:01:00Z',
    });

    expect(api.list).toHaveBeenCalledTimes(2);
    expect(source.items()[0].kind).toBe('export-ready');
    expect(toast.show).toHaveBeenCalledWith(
      'success',
      'notifications.toast.exportReadyTitle',
      'notifications.toast.exportReadyFile',
      8000,
      expect.objectContaining({ label: 'notifications.actions.download' }),
    );

    const action = toast.show.mock.calls[0][4] as { onClick: () => void };
    action.onClick();
    await vi.waitFor(() => expect(downloads.download).toHaveBeenCalledWith(expect.any(Blob), 'sales-dec.xlsx'));
  });

  it('shows a danger toast with translated error code when requester job fails', () => {
    const queued = makeJob({ id: 'job-2', state: 'Running', requestedBy: 'user-1' });
    const failed = makeJob({
      id: 'job-2',
      state: 'Failed',
      requestedBy: 'user-1',
      errorCode: 'ExportJob.ExecutionFailed',
    });
    const { api, toast, exportJobCompleted$ } = createSut({
      role: 'Manager',
      initialJobs: [queued],
    });

    api.list.mockReturnValueOnce(of({ items: [failed], nextCursor: null }));
    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-2'],
      occurredOn: '2026-12-08T10:02:00Z',
    });

    expect(toast.show).toHaveBeenCalledWith(
      'danger',
      'notifications.toast.exportFailedTitle',
      'apiErrors.exportJobExecutionFailed',
      6000,
    );
  });

  it('does not show completion toast for jobs requested by another user', () => {
    const queued = makeJob({ id: 'job-other', state: 'Queued', requestedBy: 'user-other' });
    const completed = makeJob({
      id: 'job-other',
      state: 'Completed',
      requestedBy: 'user-other',
      fileName: 'other.xlsx',
      canDownload: true,
    });
    const { api, toast, exportJobCompleted$ } = createSut({
      role: 'Owner',
      initialJobs: [queued],
    });

    api.list.mockReturnValueOnce(of({ items: [completed], nextCursor: null }));
    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-other'],
      occurredOn: '2026-12-08T10:02:00Z',
    });

    expect(toast.show).not.toHaveBeenCalled();
  });

  it('resyncs on SignalR reconnect and clears in-memory state on shop detach', () => {
    const { source, api, reconnected$, triggerDetach } = createSut({
      initialJobs: [makeJob({ id: 'job-1' })],
    });

    reconnected$.next();
    expect(api.list).toHaveBeenCalledTimes(2);
    expect(source.items()).toHaveLength(1);

    triggerDetach();
    expect(source.items()).toEqual([]);
  });

  it('optimistically prepends queued jobs and emits started toast on enqueue', async () => {
    const { source, toast } = createSut({ initialJobs: [] });

    await firstValueFrom(
      source.enqueue({
        operationKey: 'op-123',
        kind: 'Sales',
        parameters: { format: 'xlsx', level: 'summary' },
      }),
    );

    expect(source.items()).toHaveLength(1);
    expect(source.items()[0].id).toBe('job-new');
    expect(toast.show).toHaveBeenCalledWith(
      'info',
      'notifications.toast.exportStartedTitle',
      'notifications.toast.exportStartedDetail',
    );
  });

  it('retries failed jobs with a fresh operationKey and degrades silently on 403', async () => {
    const failed = makeJob({
      id: 'job-failed',
      state: 'Failed',
      errorCode: 'ExportJob.ExecutionFailed',
    });
    const { source, api } = createSut({ initialJobs: [failed] });

    await source.handleAction(source.items()[0]);
    expect(api.create).toHaveBeenCalledWith(
      { userId: 'user-1', shopId: 'shop-1' },
      expect.objectContaining({
        kind: 'Sales',
        operationKey: expect.any(String),
      }),
    );

    api.list.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 403 })));
    source.refresh();
    expect(source.items()).toEqual([]);
    expect(source.errorKey()).toBe('');
  });

  it('still saves a download when a realtime refresh lands while the file is downloading', async () => {
    const ready = makeJob({ id: 'job-ready', state: 'Completed', fileName: 'ready.xlsx', canDownload: true });
    const { source, api, downloads, exportJobCompleted$ } = createSut({ initialJobs: [ready] });
    const pendingFile = new Subject<HttpResponse<Blob>>();
    api.downloadFile.mockReturnValueOnce(pendingFile.asObservable());

    const download = source.downloadJob(ready);
    exportJobCompleted$.next({
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-other'],
      occurredOn: '2026-12-08T10:03:00Z',
    });
    pendingFile.next(new HttpResponse({ body: new Blob(['excel']) }));
    pendingFile.complete();
    await download;

    expect(api.list).toHaveBeenCalledTimes(2);
    expect(downloads.download).toHaveBeenCalledWith(expect.any(Blob), 'ready.xlsx');
  });

  it('shows no toasts for historic jobs until a baseline job list has loaded', () => {
    const historic = makeJob({ id: 'job-old', state: 'Completed', fileName: 'old.xlsx', canDownload: true });
    const queued = makeJob({ id: 'job-new', state: 'Queued' });
    const completed = makeJob({ id: 'job-new', state: 'Completed', fileName: 'new.xlsx', canDownload: true });
    const { source, api, toast, exportJobCompleted$ } = createSut({ initialLoadFails: true });
    const push = {
      eventType: 'ExportJobCompleted',
      shopId: 'shop-1',
      changedIds: ['job-new'],
      occurredOn: '2026-12-08T10:04:00Z',
    };
    expect(source.errorKey()).toBe('notifications.errors.loadFailed');

    api.list.mockReturnValueOnce(of({ items: [historic, queued], nextCursor: null }));
    exportJobCompleted$.next(push);
    expect(toast.show).not.toHaveBeenCalled();

    api.list.mockReturnValueOnce(of({ items: [historic, completed], nextCursor: null }));
    exportJobCompleted$.next(push);
    expect(toast.show).toHaveBeenCalledTimes(1);
    expect(toast.show).toHaveBeenCalledWith(
      'success',
      'notifications.toast.exportReadyTitle',
      'notifications.toast.exportReadyFile',
      8000,
      expect.anything(),
    );
  });

  it('surfaces AuditSearch jobs in notifications and supports retry when failed', async () => {
    const failedAuditJob = makeJob({
      id: 'audit-job-1',
      kind: 'AuditSearch',
      state: 'Failed',
      parameters: {
        from: '2026-10-01T00:00:00.000Z',
        to: '2026-10-31T23:59:59.999Z',
        action: 'Sale.Cancelled',
      },
      errorCode: 'ExportJob.ExecutionFailed',
    });
    const { source, api } = createSut({ role: 'Owner', initialJobs: [failedAuditJob] });

    expect(source.items()[0].titleKey).toBe('notifications.export.kinds.AuditSearch');
    expect(source.items()[0].action?.kind).toBe('retry');

    await source.handleAction(source.items()[0]);
    expect(api.create).toHaveBeenCalledWith(
      { userId: 'user-1', shopId: 'shop-1' },
      expect.objectContaining({
        kind: 'AuditSearch',
        parameters: failedAuditJob.parameters,
      }),
    );
  });
});
