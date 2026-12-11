import { type Signal } from '@angular/core';
import type { BillingDocumentApi } from './billing-document-api.service';
import {
  type InvoiceList,
  type InvoicePreview,
  type InvoiceScope,
  type InvoiceSupersessionPreview,
  type InvoiceVersion,
} from './billing-document-api.service';
import type { BillingDocumentDrafts } from './billing-document-drafts';
import { type CleanupState } from './billing-document-drafts';
import {
  CLEANUP_FAILED_KEY,
  classifyAuthorityLoss,
  definiteRefusalCodes,
  errorCode,
  formatHistoryRefreshKey,
  isRecentMfaRequired,
  reloadCodes,
} from './billing-document-errors';
import { isSupersedeIntent, prepareCorrection, prepareInvoice, type InvoiceIntent } from './billing-document-file';
import { readInvoicePreview } from './billing-document-history';

export type DocumentInvocation = InvoiceScope & { current: () => boolean };

export interface DocumentWorkflowHost {
  readonly api: BillingDocumentApi;
  readonly drafts: BillingDocumentDrafts;
  readonly view: Signal<InvoiceList | null>;
  revision: number;
  cleanup: CleanupState | null;
  setPending(intent: InvoiceIntent | null): void;
  setCleanupKey(key: string | null): void;
  setConfirmedVersion(version: InvoiceVersion | null): void;
  setSavedMessage(key: string): void;
  setError(key: string): void;
  setReauthenticate(value: boolean): void;
  setPreview(bytes: ArrayBuffer, preview: InvoicePreview): void;
  setCorrectionPreview(bytes: ArrayBuffer, preview: InvoiceSupersessionPreview): void;
  clearPreview(): void;
  invalidateView(): void;
  applyHistory(view: InvoiceList): void;
  applyAuthorityLoss(error: unknown): boolean;
}

export async function previewInvoiceUpload(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  file: File | null,
  form: HTMLFormElement,
): Promise<void> {
  const { bytes, metadata } = await prepareInvoice(file, form);
  await readInvoicePreview(
    scope.current,
    host.view,
    () => host.api.preview(scope, metadata),
    (result) => host.setPreview(bytes, result),
    () => reloadInvoiceAfterConflict(host, scope),
  );
}

export async function previewInvoiceCorrection(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  targetVersionId: string,
  file: File | null,
  form: HTMLFormElement,
): Promise<void> {
  const { bytes, metadata, reason } = await prepareCorrection(file, form);
  await readInvoicePreview(
    scope.current,
    host.view,
    () => host.api.previewSupersede(scope, targetVersionId, metadata, reason),
    (result) => host.setCorrectionPreview(bytes, result),
    () => reloadInvoiceAfterConflict(host, scope),
  );
}

export async function loadOlderInvoices(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  before: number,
  currentBefore: () => number | null,
  append: (documents: readonly InvoiceVersion[]) => void,
): Promise<void> {
  const page = await host.api.list(scope, before);
  if (scope.current() && currentBefore() === before) {
    append(page.documents);
  }
}

export async function refreshStaleInvoiceHistory(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
): Promise<void> {
  if (host.cleanup && !(await trySyncInvoiceCleanup(host, scope))) {
    if (scope.current()) host.setError(CLEANUP_FAILED_KEY);
    return;
  }
  if (scope.current()) {
    await refreshCanonicalInvoiceHistory(host, scope);
  }
}

export async function runScopedDocumentWork(
  context: {
    readonly admin: string | null;
    readonly session: string | null;
    readonly account: string;
    readonly order: string;
    readonly allowed: () => boolean;
    readonly busy: () => boolean;
    readonly generation: () => number;
    readonly currentAdmin: () => string | null;
    readonly currentSession: () => string | null;
    readonly currentAccount: () => string;
    readonly currentOrder: () => string;
    readonly setBusy: (value: boolean) => void;
    readonly setError: (value: string) => void;
    readonly setReauthenticate: (value: boolean) => void;
    readonly onError: (error: unknown) => void;
  },
  work: (scope: DocumentInvocation) => Promise<void>,
): Promise<void> {
  const { admin, session, account, order } = context;
  if (!admin || !session || !account || !order || !context.allowed() || context.busy()) return;
  const generation = context.generation();
  const current = () =>
    generation === context.generation()
    && context.allowed()
    && context.currentAdmin() === admin
    && context.currentSession() === session
    && context.currentAccount() === account
    && context.currentOrder() === order;
  context.setBusy(true);
  context.setError('');
  context.setReauthenticate(false);
  try {
    await work({ admin, session, account, order, current });
  } catch (error) {
    if (current()) context.onError(error);
  } finally {
    if (generation === context.generation()) context.setBusy(false);
  }
}

export async function claimAndFinishInvoice(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  command: InvoiceIntent,
): Promise<void> {
  const draft = await host.drafts.claim(scope, host.revision, command);
  if (!scope.current()) return;
  host.revision = draft.revision;
  host.setPending(draft.pending ?? null);
  host.clearPreview();
  if (draft.pending?.operationKey === command.operationKey) {
    await finishInvoiceUpload(host, scope, command, false);
  } else if (!draft.pending) {
    await loadInvoiceHistory(host, scope);
  }
}

export async function loadInvoiceHistory(host: DocumentWorkflowHost, scope: DocumentInvocation): Promise<void> {
  const draft = await host.drafts.read(scope);
  if (!scope.current()) return;
  host.revision = draft.revision;
  try {
    const view = await host.api.list(scope);
    if (!scope.current()) return;
    host.setPending(draft.pending ?? null);
    host.applyHistory(view);
  } catch (error) {
    if (scope.current() && !classifyAuthorityLoss(error)) host.setPending(draft.pending ?? null);
    throw error;
  }
}

export async function trySyncInvoiceCleanup(host: DocumentWorkflowHost, scope: DocumentInvocation): Promise<boolean> {
  if (!host.cleanup) return true;
  const synced = await host.drafts.settleAndSync(scope, host.cleanup, scope.current);
  if (!synced) return false;
  host.revision = synced.revision;
  host.setPending(synced.pending);
  host.cleanup = null;
  host.setCleanupKey(null);
  return true;
}

export async function refreshCanonicalInvoiceHistory(host: DocumentWorkflowHost, scope: DocumentInvocation): Promise<void> {
  try {
    const refreshed = await host.api.list(scope);
    if (scope.current()) host.applyHistory(refreshed);
  } catch (error) {
    if (scope.current() && !host.applyAuthorityLoss(error)) {
      const recentMfa = isRecentMfaRequired(error);
      host.setReauthenticate(recentMfa);
      host.setError(formatHistoryRefreshKey(recentMfa));
    }
  }
}

export async function reloadInvoiceAfterConflict(host: DocumentWorkflowHost, scope: DocumentInvocation): Promise<boolean> {
  host.invalidateView();
  try {
    const refreshed = await host.api.list(scope);
    if (scope.current()) host.applyHistory(refreshed);
    return false;
  } catch (error) {
    return scope.current() && host.applyAuthorityLoss(error);
  }
}

export async function finishInvoiceUpload(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  intent: InvoiceIntent,
  lookup: boolean,
): Promise<void> {
  let saved: InvoiceVersion;
  try {
    saved = await host.api.finish(scope, intent, lookup);
  } catch (error) {
    if (await handleFinishFailure(host, scope, intent, lookup, error)) return;
    throw error;
  }
  if (!scope.current()) return;
  host.invalidateView();
  host.setPending(null);
  host.setConfirmedVersion(saved);
  host.cleanup = { operationKey: intent.operationKey, settled: false };
  host.setCleanupKey(intent.operationKey);
  host.setSavedMessage(
    isSupersedeIntent(intent) ? 'resolution.documents.savedCorrection' : 'resolution.documents.savedAttached',
  );
  if (!(await trySyncInvoiceCleanup(host, scope))) {
    if (scope.current()) host.setError(CLEANUP_FAILED_KEY);
    return;
  }
  if (scope.current()) await refreshCanonicalInvoiceHistory(host, scope);
}

async function handleFinishFailure(
  host: DocumentWorkflowHost,
  scope: DocumentInvocation,
  intent: InvoiceIntent,
  lookup: boolean,
  error: unknown,
): Promise<boolean> {
  const code = errorCode(error);
  if (!scope.current() || lookup || !code || !definiteRefusalCodes.has(code)) return false;
  if (reloadCodes.has(code)) host.invalidateView();
  host.setPending(null);
  host.cleanup = { operationKey: intent.operationKey, settled: false };
  host.setCleanupKey(intent.operationKey);
  if (!(await trySyncInvoiceCleanup(host, scope))) {
    if (scope.current()) host.invalidateView();
    return false;
  }
  if (!scope.current()) return false;
  return reloadCodes.has(code) ? reloadInvoiceAfterConflict(host, scope) : false;
}
