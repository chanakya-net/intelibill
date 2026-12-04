export type LoadState = 'idle' | 'loading' | 'ready' | 'error';

export type ReconciliationTab = 'cases' | 'browser' | 'recovery';

export type CaseDetailTab = 'overview' | 'invoice' | 'audit';

export interface SupportExportFile {
  readonly fileName: string;
  readonly checksum: string;
}

/**
 * The last support export this browser's user confirmed saving, every file of it; the hand-off check counts its
 * invoices as safe. A download that was only started is never recorded.
 */
export interface SupportExportRecord {
  readonly exportedAt: string;
  readonly files: readonly SupportExportFile[];
  readonly clientSaleIds: readonly string[];
}

export interface PendingSubmission {
  readonly signature: string;
  readonly operationId: string;
}

export interface ConsoleMessage {
  readonly kind: 'success' | 'error';
  readonly key: string;
}

export interface LocalQueueCounts {
  readonly pending: number;
  readonly failed: number;
  readonly needsReview: number;
}
