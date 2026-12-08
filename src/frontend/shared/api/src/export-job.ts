export const EXPORT_JOB_KINDS = [
  'Sales',
  'ProfitLoss',
  'Tally',
  'TallyBatch',
  'TallyOpeningBalances',
  'Gstr1',
  'Gstr2b',
  'Gstr3b',
  'AuditSearch',
] as const;

export type ExportJobKind = (typeof EXPORT_JOB_KINDS)[number];

export const EXPORT_JOB_STATES = [
  'Queued',
  'Running',
  'Completed',
  'Failed',
  'Expired',
] as const;

export type ExportJobState = (typeof EXPORT_JOB_STATES)[number];

export interface SalesExportJobParameters {
  readonly format: 'xlsx' | 'pdf';
  readonly level: 'summary' | 'line-items';
  readonly startDate?: string;
  readonly endDate?: string;
}

export interface ProfitLossExportJobParameters {
  readonly format?: 'xlsx';
  readonly from?: string;
  readonly to?: string;
  readonly type?: string;
  readonly search?: string;
}

export interface TallyExportJobParameters {
  readonly from: string;
  readonly to: string;
  readonly scope?: 'All' | 'Masters' | 'Vouchers';
}

export interface TallyBatchExportJobParameters {
  readonly from: string;
  readonly to: string;
  readonly scope?: 'All' | 'Masters' | 'Vouchers';
  readonly mode: 'OnlyNew' | 'Full';
}

export interface TallyOpeningBalancesExportJobParameters {
  readonly asOf: string;
}

export interface Gstr1ExportJobParameters {
  readonly returnType: 'gstr1' | 'iff';
  readonly period: string;
  readonly format?: 'json' | 'xlsx';
}

export interface Gstr2bExportJobParameters {
  readonly period: string;
  readonly kind: 'reconciliation' | 'ims-advice';
  readonly format?: 'xlsx';
}

export interface Gstr3bExportJobParameters {
  readonly period: string;
  readonly format: 'xlsx' | 'pdf';
  readonly view?: 'current' | 'filed';
}

export interface AuditSearchExportJobParameters {
  readonly from: string;
  readonly to: string;
  readonly action?: string;
  readonly entityType?: string;
  readonly entityId?: string;
  readonly actorUserId?: string;
}

export interface ExportJobParametersMap {
  readonly Sales: SalesExportJobParameters;
  readonly ProfitLoss: ProfitLossExportJobParameters;
  readonly Tally: TallyExportJobParameters;
  readonly TallyBatch: TallyBatchExportJobParameters;
  readonly TallyOpeningBalances: TallyOpeningBalancesExportJobParameters;
  readonly Gstr1: Gstr1ExportJobParameters;
  readonly Gstr2b: Gstr2bExportJobParameters;
  readonly Gstr3b: Gstr3bExportJobParameters;
  readonly AuditSearch: AuditSearchExportJobParameters;
}

export type ExportJobParameters = ExportJobParametersMap[ExportJobKind];

export type CreateExportJobRequest<TKind extends ExportJobKind = ExportJobKind> = {
  readonly [K in TKind]: {
    readonly operationKey: string;
    readonly kind: K;
    readonly parameters: ExportJobParametersMap[K];
  };
}[TKind];

export interface ExportJobDto {
  readonly id: string;
  readonly shopId: string;
  readonly kind: ExportJobKind;
  readonly state: ExportJobState;
  readonly operationKey: string;
  readonly parameters: Readonly<Record<string, unknown>>;
  readonly requestedBy: string;
  readonly createdAt: string;
  readonly startedAt: string | null;
  readonly completedAt: string | null;
  readonly expiresAt: string | null;
  readonly fileName: string | null;
  readonly contentType: string | null;
  readonly sizeBytes: number | null;
  readonly contentSha256: string | null;
  readonly resultMetadata: Readonly<Record<string, unknown>> | null;
  readonly errorCode: string | null;
  readonly errorMessage: string | null;
  readonly canDownload: boolean;
}

export interface ExportJobListResponse {
  readonly items: readonly ExportJobDto[];
  readonly nextCursor: string | null;
}

export interface ExportJobListQuery {
  readonly limit?: number;
  readonly cursor?: string | null;
  readonly state?: ExportJobState;
  readonly kind?: ExportJobKind;
}
