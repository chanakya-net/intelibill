import { HttpErrorResponse } from '@angular/common/http';
import { problemCode } from '@intelibill/api';
import { InvoiceInputError } from './billing-document-file';

export type AuthorityLoss = 'capability' | 'session';

export const definiteRefusalCodes = new Set<string>([
  'BillingDocument.Invalid',
  'BillingDocument.ContentInvalid',
  'BillingDocument.ContentMismatch',
  'BillingDocument.TooLarge',
  'BillingDocument.MediaTypeUnsupported',
  'BillingDocument.OrderNotFound',
  'BillingDocument.PredecessorNotFound',
  'BillingDocument.AlreadyAttached',
  'BillingDocument.PredecessorStale',
  'BillingDocument.PreviewStale',
]);

export const reloadCodes = new Set([
  'BillingDocument.AlreadyAttached',
  'BillingDocument.PredecessorStale',
  'BillingDocument.PredecessorNotFound',
]);

export const CLEANUP_FAILED_KEY = 'resolution.documents.errors.cleanupFailed';

const inputErrorKeys: Readonly<Record<string, string>> = {
  'Select a PDF with a valid file name.': 'resolution.documents.errors.invalidFileName',
  'PDFs must be no larger than 10 MiB.': 'resolution.documents.errors.BillingDocument.TooLarge',
  'Enter the issuer, issuing reference and issue date.': 'resolution.documents.errors.missingMetadata',
  'Select a valid PDF.': 'resolution.documents.errors.BillingDocument.ContentInvalid',
  'Select a PDF file.': 'resolution.documents.errors.BillingDocument.MediaTypeUnsupported',
  'Enter a correction reason (1 to 400 characters).': 'resolution.documents.errors.missingReason',
  'The order changed. Load the order and review the invoice again.': 'resolution.documents.errors.orderChanged',
};

export function errorCode(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  const direct = problemCode(error.error);
  if (direct) return direct;
  if (typeof error.error === 'string') {
    try {
      return problemCode(JSON.parse(error.error));
    } catch {
      return null;
    }
  }
  return null;
}

export function isReloadRefusal(error: unknown): boolean {
  const code = errorCode(error);
  return code !== null && reloadCodes.has(code);
}

export function isRecentMfaRequired(error: unknown): boolean {
  return errorCode(error) === 'ManualPayment.RecentMfaRequired';
}

export function classifyAuthorityLoss(error: unknown): AuthorityLoss | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  const code = errorCode(error);
  if (error.status === 401 || code === 'Admin.SessionEnded') return 'session';
  if (error.status === 403 && (code === 'ManualPayment.AccessDenied' || code === 'Admin.AccessDenied' || !code))
    return 'capability';
  return null;
}

export function authorityLossKey(loss: AuthorityLoss): string {
  return loss === 'session' ? 'resolution.documents.errors.session' : 'resolution.documents.errors.denied';
}

export function formatRefusalKey(error: unknown, hasPending: boolean, recentMfa: boolean): string {
  if (recentMfa) return 'resolution.documents.errors.recentMfa';
  if (hasPending) return 'resolution.documents.errors.unresolved';
  if (error instanceof InvoiceInputError) return inputErrorKeys[error.message] ?? error.message;
  const code = errorCode(error);
  return code && definiteRefusalCodes.has(code)
    ? `resolution.documents.errors.${code}`
    : 'resolution.documents.errors.unavailable';
}

export function formatHistoryRefreshKey(recentMfa: boolean): string {
  return recentMfa ? 'resolution.documents.errors.historyRefreshMfa' : 'resolution.documents.errors.historyRefresh';
}

export function formatInvoiceMoney(amountPaise: number, currency: string, locale = 'en-IN'): string {
  return new Intl.NumberFormat(locale, { style: 'currency', currency }).format(amountPaise / 100);
}

export function assertOrderSnapshotUnchanged(
  current: { readonly snapshotHash: string; readonly revision: number } | undefined,
  next: { readonly snapshotHash: string; readonly revision: number },
) {
  if (next.snapshotHash !== current?.snapshotHash || next.revision !== current.revision)
    throw new InvoiceInputError('The order changed. Load the order and review the invoice again.');
}
