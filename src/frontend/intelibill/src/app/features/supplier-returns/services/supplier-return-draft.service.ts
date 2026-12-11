import { Injectable } from '@angular/core';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { classifySupplierReturnFailure } from './supplier-return-errors';
import type { SupplierReturnMutationPayload, SupplierReturnDraftRecord, SupplierReturnEditableDraft } from './supplier-return.models';
import { guidIdentity } from './supplier-return-outcome';

function canonicalTarget(targetId: string): string {
  const separator = targetId.indexOf(':') + 1;
  return targetId.slice(0, separator) + guidIdentity(targetId.slice(separator));
}

function selectDraft(records: SupplierReturnDraftRecord[], targetId: string) {
  const matches = records.filter((record) => canonicalTarget(record.targetId) === targetId);
  const canonical = matches.find((record) => record.targetId === targetId);
  // Older clients could leave a pending alias next to an editable canonical draft.
  return (
    (canonical?.pending ? canonical : matches.find((record) => record.pending)) ??
    (canonical?.confirmedOperationKey
      ? canonical
      : matches.find((record) => record.confirmedOperationKey)) ??
    canonical ??
    matches[0] ??
    null
  );
}

export class SupplierReturnDraftConflictError extends Error {
  constructor() {
    super('SupplierReturn draft changed in another tab or is frozen.');
  }
}

/** One read-modify-write transaction is the cross-tab claim and durability boundary. */
@Injectable({ providedIn: 'root' })
export class SupplierReturnDraftService {
  private readonly store = 'drafts';
  private readonly confirmations = 'confirmations';
  async load(scope: ScopeOwner, targetId: string): Promise<SupplierReturnDraftRecord | null> {
    return this.transact(scope, canonicalTarget(targetId), 'readonly', (current) => current, true);
  }
  save(
    scope: ScopeOwner,
    targetId: string,
    draft: SupplierReturnEditableDraft,
    expectedRevision: number,
  ): Promise<SupplierReturnDraftRecord> {
    return this.edit(scope, targetId, draft, expectedRevision, false);
  }
  prepare(
    scope: ScopeOwner,
    targetId: string,
    draft: SupplierReturnEditableDraft,
    expectedRevision: number,
  ): Promise<SupplierReturnDraftRecord> {
    return this.edit(scope, targetId, draft, expectedRevision, true);
  }
  private async edit(
    scope: ScopeOwner,
    targetId: string,
    draft: SupplierReturnEditableDraft,
    revision: number,
    prepare: boolean,
  ): Promise<SupplierReturnDraftRecord> {
    const snapshot = structuredClone(draft);
    const canonical = canonicalTarget(targetId);
    const record = await this.transact(
      scope,
      canonical,
      'readwrite',
      (current) => {
        if (prepare && current?.pending)
          return {
            ...current,
            revision: current.revision + 1,
            pending: { ...current.pending, status: 'unknown' },
            updatedAt: new Date().toISOString(),
          };
        if (
          current?.pending ||
          current?.confirmedOperationKey ||
          (current?.revision ?? 0) !== revision
        )
          throw new SupplierReturnDraftConflictError();
        const operationKey = prepare ? crypto.randomUUID() : null;
        return {
          schemaVersion: 1,
          userId: scope.userId,
          shopId: scope.shopId,
          targetId: canonical,
          revision: revision + 1,
          draft: snapshot,
          pending: operationKey
            ? {
                operationKey,
                status: 'sending',
                payload: this.payload(snapshot, operationKey),
              }
            : null,
          confirmedOperationKey: null,
          updatedAt: new Date().toISOString(),
        };
      },
      true,
    );
    return record;
  }
  /** A reopened retry must establish its uncertainty durably before it may send. The identity
   * and frozen content are checked inside the same claim transaction, so a disappeared or
   * replaced operation cannot be sent from an earlier in-memory snapshot. */
  async claimRecovery(
    scope: ScopeOwner,
    targetId: string,
    operationKey: string,
    payload: SupplierReturnMutationPayload,
  ): Promise<SupplierReturnDraftRecord> {
    const expectedPayload = JSON.stringify(payload);
    const claimed = await this.transact(scope, targetId, 'readwrite', (current) => {
      if (
        !current?.pending ||
        current.pending.operationKey !== operationKey ||
        JSON.stringify(current.pending.payload) !== expectedPayload
      )
        throw new SupplierReturnDraftConflictError();
      return {
        ...current,
        revision: current.revision + 1,
        pending: { ...current.pending, status: 'unknown' },
        updatedAt: new Date().toISOString(),
      };
    });
    return claimed;
  }

  async markUnknown(scope: ScopeOwner, targetId: string, operationKey: string): Promise<void> {
    await this.transact(scope, targetId, 'readwrite', (current) =>
      current?.pending?.operationKey === operationKey
        ? {
            ...current,
            revision: current.revision + 1,
            pending: { ...current.pending, status: 'unknown' },
            updatedAt: new Date().toISOString(),
          }
        : current,
    );
  }
  async settle(
    scope: ScopeOwner,
    targetId: string,
    operationKey: string,
    outcome: 'confirmed' | 'rejected',
  ): Promise<SupplierReturnDraftRecord | null> {
    return this.transact(scope, targetId, 'readwrite', (current) =>
      current?.pending?.operationKey === operationKey
        ? {
            ...current,
            revision: current.revision + 1,
            pending: null,
            confirmedOperationKey: outcome === 'confirmed' ? operationKey : null,
            updatedAt: new Date().toISOString(),
          }
        : current,
    );
  }
  /** The current durable status, rather than a pre-HTTP snapshot, owns failure settlement. */
  async settleFailure(
    scope: ScopeOwner,
    targetId: string,
    operationKey: string,
    error: unknown,
    recovery: boolean,
  ): Promise<{
    record: SupplierReturnDraftRecord | null;
    outcome: 'unknown' | 'rejected';
    matched: boolean;
  }> {
    let outcome: 'unknown' | 'rejected' = 'unknown';
    let matched = false;
    const record = await this.transact(scope, targetId, 'readwrite', (current) => {
      if (current?.pending?.operationKey !== operationKey) return current;
      matched = true;
      outcome = classifySupplierReturnFailure(
        error,
        recovery || current.pending.status === 'unknown',
      );
      return {
        ...current,
        revision: current.revision + 1,
        pending: outcome === 'unknown' ? { ...current.pending, status: 'unknown' } : null,
        updatedAt: new Date().toISOString(),
      };
    });
    return { record, outcome, matched };
  }

  /** Immutable, operation-specific evidence survives another tab cleaning the draft tombstone. */
  async isConfirmed(scope: ScopeOwner, targetId: string, operationKey: string): Promise<boolean> {
    let confirmed = false;
    await this.transact(scope, targetId, 'readonly', (current, proofs) => {
      confirmed = current?.confirmedOperationKey === operationKey;
      const request = proofs.get([scope.userId, scope.shopId, targetId, operationKey]);
      request.onsuccess = () => {
        confirmed ||= !!request.result;
      };
      return current;
    });
    return confirmed;
  }

  /** Only the exact confirmed operation may clean its draft; replacements are untouched. */
  async clearConfirmed(
    scope: ScopeOwner,
    targetId: string,
    operationKey: string,
  ): Promise<boolean> {
    let cleared = false;
    await this.transact(scope, targetId, 'readwrite', (current) => {
      if (current?.confirmedOperationKey !== operationKey) return current;
      cleared = true;
      return null;
    });
    return cleared;
  }

  /** A stale editor cannot discard another tab's pending work or a newer revision. */
  async discard(scope: ScopeOwner, targetId: string, expectedRevision: number): Promise<void> {
    await this.transact(scope, targetId, 'readwrite', (current) => {
      if (current && (current.pending || current.revision !== expectedRevision))
        throw new SupplierReturnDraftConflictError();
      return null;
    });
  }
  private payload(
    draft: SupplierReturnEditableDraft,
    operationKey: string,
  ): SupplierReturnMutationPayload {
    return { ...draft.payload, operationKey };
  }

  private transact(
    scope: ScopeOwner,
    targetId: string,
    mode: IDBTransactionMode,
    update: (
      current: SupplierReturnDraftRecord | null,
      proofs: IDBObjectStore,
    ) => SupplierReturnDraftRecord,
    includeAliases?: boolean,
  ): Promise<SupplierReturnDraftRecord>;
  private transact(
    scope: ScopeOwner,
    targetId: string,
    mode: IDBTransactionMode,
    update: (
      current: SupplierReturnDraftRecord | null,
      proofs: IDBObjectStore,
    ) => SupplierReturnDraftRecord | null,
    includeAliases?: boolean,
  ): Promise<SupplierReturnDraftRecord | null>;
  private async transact(
    scope: ScopeOwner,
    targetId: string,
    mode: IDBTransactionMode,
    update: (
      current: SupplierReturnDraftRecord | null,
      proofs: IDBObjectStore,
    ) => SupplierReturnDraftRecord | null,
    includeAliases = false,
  ): Promise<SupplierReturnDraftRecord | null> {
    if (!scope.userId || !scope.shopId || !targetId)
      throw new Error('SupplierReturn owner is incomplete.');
    const db = await this.open();
    try {
      return await new Promise((resolve, reject) => {
        const tx = db.transaction([this.store, this.confirmations], mode);
        const store = tx.objectStore(this.store);
        const key = [scope.userId, scope.shopId, targetId];
        let result: SupplierReturnDraftRecord | null = null;
        let failure: unknown;
        tx.oncomplete = () => resolve(result);
        tx.onabort = tx.onerror = () =>
          reject(failure ?? tx.error ?? new Error('SupplierReturn storage transaction failed.'));
        const request = includeAliases
          ? store.getAll(
              IDBKeyRange.bound([scope.userId, scope.shopId], [scope.userId, scope.shopId, []]),
            )
          : store.get(key);
        request.onsuccess = () => {
          try {
            const current = includeAliases
              ? selectDraft(request.result as SupplierReturnDraftRecord[], targetId)
              : ((request.result as SupplierReturnDraftRecord | undefined) ?? null);
            result = update(current, tx.objectStore(this.confirmations));
            if (mode === 'readwrite') {
              const operationKey =
                this.confirmedOperationKey(result, current);
              if (operationKey)
                tx.objectStore(this.confirmations).put({
                  userId: scope.userId,
                  shopId: scope.shopId,
                  targetId: targetId,
                  operationKey,
                });
            }
            if (mode === 'readwrite' && result !== current) {
              if (result) store.put(result);
              if (current && result?.targetId !== current.targetId)
                store.delete([scope.userId, scope.shopId, current.targetId]);
            }
          } catch (error) {
            failure = error;
            tx.abort();
          }
        };
      });
    } finally {
      db.close();
    }
  }
  private confirmedOperationKey(result: SupplierReturnDraftRecord | null, current: SupplierReturnDraftRecord | null) {
    return result?.confirmedOperationKey ??
      (result === null ? current?.confirmedOperationKey : null);
  }

  private open(): Promise<IDBDatabase> {
    if (typeof indexedDB === 'undefined')
      return Promise.reject(new Error('IndexedDB is unavailable.'));
    return new Promise((resolve, reject) => {
      const request = indexedDB.open('intelibill-supplier-returns', 2);
      let blocked = false;
      request.onupgradeneeded = () => {
        if (!request.result.objectStoreNames.contains(this.confirmations))
          request.result.createObjectStore(this.confirmations, {
            keyPath: ['userId', 'shopId', 'targetId', 'operationKey'],
          });
        if (!request.result.objectStoreNames.contains(this.store))
          request.result.createObjectStore(this.store, {
            keyPath: ['userId', 'shopId', 'targetId'],
          });
      };
      request.onblocked = () => {
        blocked = true;
        reject(new Error('SupplierReturn storage is blocked.'));
      };
      request.onerror = () => reject(request.error);
      request.onsuccess = () => {
        if (blocked) {
          request.result.close();
          return;
        }
        request.result.onversionchange = () => request.result.close();
        resolve(request.result);
      };
    });
  }
}
