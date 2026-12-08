import type { ExportJobDto, ExportJobKind, ExportJobState } from '@intelibill/api';
import type { IbTagTone } from '@intelibill/ui';

import { buildRetryRequest } from './export-job-retry.util';
import type { ExportNotificationItem, ExportNotificationKind } from './notification.models';

export const EXPORT_JOB_KIND_TITLE_KEYS: Readonly<Record<ExportJobKind, string>> = {
  Sales: 'notifications.export.kinds.Sales',
  ProfitLoss: 'notifications.export.kinds.ProfitLoss',
  Tally: 'notifications.export.kinds.Tally',
  TallyBatch: 'notifications.export.kinds.TallyBatch',
  TallyOpeningBalances: 'notifications.export.kinds.TallyOpeningBalances',
  Gstr1: 'notifications.export.kinds.Gstr1',
  Gstr2b: 'notifications.export.kinds.Gstr2b',
  Gstr3b: 'notifications.export.kinds.Gstr3b',
  AuditSearch: 'notifications.export.kinds.AuditSearch',
};

const JOB_STATE_STATUS_KEYS: Readonly<Record<ExportJobState, string>> = {
  Queued: 'notifications.export.status.Queued',
  Running: 'notifications.export.status.Running',
  Completed: 'notifications.export.status.Completed',
  Failed: 'notifications.export.status.Failed',
  Expired: 'notifications.export.status.Expired',
};

const JOB_STATE_TO_KIND: Readonly<Record<ExportJobState, ExportNotificationKind>> = {
  Queued: 'export-queued',
  Running: 'export-running',
  Completed: 'export-ready',
  Failed: 'export-failed',
  Expired: 'export-expired',
};

const JOB_STATE_TO_TONE: Readonly<Record<ExportJobState, IbTagTone>> = {
  Queued: 'info',
  Running: 'info',
  Completed: 'success',
  Failed: 'danger',
  Expired: 'neutral',
};

export function mapExportJobToNotification(
  job: ExportJobDto,
  downloading: boolean,
  retrying: boolean,
  resolveErrorKey: (errorCode: string | null) => string,
): ExportNotificationItem {
  const detail = resolveExportJobDetail(job, resolveErrorKey);
  const action = resolveExportJobAction(job, downloading, retrying);

  return {
    id: job.id,
    category: 'export',
    kind: JOB_STATE_TO_KIND[job.state],
    tone: JOB_STATE_TO_TONE[job.state],
    statusKey: JOB_STATE_STATUS_KEYS[job.state],
    titleKey: EXPORT_JOB_KIND_TITLE_KEYS[job.kind],
    detailKey: detail.key,
    detailParams: detail.params,
    fileName: job.fileName,
    createdAt: job.completedAt ?? job.createdAt,
    unread: false,
    inProgress: job.state === 'Queued' || job.state === 'Running',
    action,
    payload: job,
  };
}

function resolveExportJobDetail(
  job: ExportJobDto,
  resolveErrorKey: (errorCode: string | null) => string,
): { readonly key: string; readonly params?: Readonly<Record<string, string | number>> } {
  if (job.state === 'Queued' || job.state === 'Running') {
    return { key: 'notifications.export.detail.inProgress' };
  }
  if (job.state === 'Completed') {
    return job.fileName
      ? { key: 'notifications.export.detail.readyFile', params: { fileName: job.fileName } }
      : { key: 'notifications.export.detail.ready' };
  }
  if (job.state === 'Expired') {
    return { key: 'notifications.export.detail.expired' };
  }
  return { key: resolveErrorKey(job.errorCode) };
}

function resolveExportJobAction(
  job: ExportJobDto,
  downloading: boolean,
  retrying: boolean,
): ExportNotificationItem['action'] {
  if (job.state === 'Completed' && job.canDownload) {
    return {
      kind: 'download',
      labelKey: 'notifications.actions.download',
      busy: downloading,
    };
  }
  if (job.state === 'Failed' && buildRetryRequest(job) !== null) {
    return {
      kind: 'retry',
      labelKey: 'notifications.actions.retry',
      busy: retrying,
    };
  }
  return undefined;
}
