import { Injectable } from '@angular/core';

import {
  OFFLINE_SALES_SNAPSHOT_ACTIVE_LEASES_STORE,
  OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE,
  OFFLINE_SALES_SNAPSHOT_BATCHES_STORE,
  OFFLINE_SALES_SNAPSHOT_DATABASE_NAME,
  OFFLINE_SALES_SNAPSHOT_DATABASE_VERSION,
  OFFLINE_SALES_SNAPSHOT_CUSTOMERS_STORE,
  OFFLINE_SALES_SNAPSHOT_DISCOUNT_RULES_STORE,
  OFFLINE_SALES_SNAPSHOT_SERVICES_STORE,
  OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE,
  type OfflineActiveLeaseSnapshot,
  type OfflineCustomerLiteSnapshot,
  type OfflineDiscountRuleSnapshot,
  type OfflineSalesSnapshotAttemptRecord,
  type OfflineSalesSnapshotMetadata,
  type OfflineSalesSnapshotScopedRecord,
  type OfflineSalesSnapshotShopPointerRecord,
  type OfflineUsableSnapshotInfo,
  configureOfflineSalesSnapshotSchema,
  isOfflineSalesSnapshotMetadata,
  hasOfflineExpiryAuthority,
  type OfflineSellableBatchSnapshot,
  type OfflineSellableServiceSnapshot,
} from '../../features/sales/utils/offline-sales-snapshot.schema';

export type {
  OfflineSalesSnapshotMetadata,
  OfflineSalesSnapshotAttemptStatus,
  OfflineSalesSnapshotAttemptRecord,
  OfflineSellableBatchSnapshot,
  OfflineCustomerLiteSnapshot,
  OfflineDiscountRuleSnapshot,
  OfflineActiveLeaseSnapshot,
  OfflineUsableSnapshotInfo,
  OfflineSellableServiceSnapshot,
} from '../../features/sales/utils/offline-sales-snapshot.schema';

function snapshotRange(snapshotId: string): IDBKeyRange {
  // The exclusive successor of the "::" prefix includes every possible entity ID suffix.
  return IDBKeyRange.bound(`${snapshotId}::`, `${snapshotId}:;`, false, true);
}

export class OfflineSalesSnapshotStore {
  constructor(private readonly connection?: IDBDatabase) {}

  private async withDatabase<T>(work: (database: IDBDatabase) => Promise<T>): Promise<T> {
    if (this.connection) return work(this.connection);

    const database = await openDatabase();
    try {
      return await work(database);
    } finally {
      database.close();
    }
  }

  async beginAttempt(metadata: OfflineSalesSnapshotMetadata, requireNew = false): Promise<void> {
    if (!metadata?.snapshotId || !metadata?.shopId || typeof indexedDB === 'undefined') {
      return;
    }

    return this.withDatabase(async (database) => {
      const attempt: OfflineSalesSnapshotAttemptRecord = {
        snapshotId: metadata.snapshotId,
        shopId: metadata.shopId,
        schemaVersion: metadata.schemaVersion,
        businessTimeZoneId: metadata.businessTimeZoneId,
        catalogVersion: metadata.catalogVersion,
        taxProfileRevision: metadata.taxProfileRevision,
        gstConversionRevision: metadata.gstConversionRevision,
        startedAt: metadata.startedAt,
        status: 'incomplete',
      };

      await new Promise<void>((resolve, reject) => {
        const transaction = database.transaction(
          [OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE],
          'readwrite',
        );

        const attempts = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE);
        const pointers = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE);

        const putAttempt = requireNew ? attempts.add(attempt) : attempts.put(attempt);
        putAttempt.onerror = () => reject(putAttempt.error);

        const getPointer = pointers.get(metadata.shopId);
        getPointer.onerror = () => reject(getPointer.error);
        getPointer.onsuccess = () => {
          const pointer = (getPointer.result as OfflineSalesSnapshotShopPointerRecord | undefined) ?? { shopId: metadata.shopId };
          const updatePointer = pointers.put({
            ...pointer,
            shopId: metadata.shopId,
            lastAttemptSnapshotId: metadata.snapshotId,
            lastAttemptStartedAt: metadata.startedAt,
            lastAttemptStatus: 'incomplete',
          });
          updatePointer.onerror = () => reject(updatePointer.error);
        };

        transaction.oncomplete = () => resolve();
        transaction.onabort = () => reject(transaction.error);
      });
    });
  }

  async writeBatch(snapshotId: string, shopId: string, batch: OfflineSellableBatchSnapshot): Promise<void> {
    await this.writeEntity(OFFLINE_SALES_SNAPSHOT_BATCHES_STORE, snapshotId, shopId, batch.batchId, batch);
  }

  async writeCustomer(snapshotId: string, shopId: string, customer: OfflineCustomerLiteSnapshot): Promise<void> {
    await this.writeEntity(OFFLINE_SALES_SNAPSHOT_CUSTOMERS_STORE, snapshotId, shopId, customer.customerId, customer);
  }

  async writeDiscountRule(snapshotId: string, shopId: string, rule: OfflineDiscountRuleSnapshot): Promise<void> {
    await this.writeEntity(OFFLINE_SALES_SNAPSHOT_DISCOUNT_RULES_STORE, snapshotId, shopId, rule.ruleId, rule);
  }

  async writeActiveLease(snapshotId: string, shopId: string, lease: OfflineActiveLeaseSnapshot): Promise<void> {
    await this.writeEntity(OFFLINE_SALES_SNAPSHOT_ACTIVE_LEASES_STORE, snapshotId, shopId, lease.leaseId, lease);
  }

  async writeService(snapshotId: string, shopId: string, service: OfflineSellableServiceSnapshot): Promise<void> {
    await this.writeEntity(OFFLINE_SALES_SNAPSHOT_SERVICES_STORE, snapshotId, shopId, service.serviceId, service);
  }

  async markComplete(snapshotId: string, shopId: string, completedAt: string, signal?: AbortSignal): Promise<void> {
    if (!snapshotId || !shopId || typeof indexedDB === 'undefined') {
      return;
    }

    return this.withDatabase(async (database) => {
      const attempt = await new Promise<OfflineSalesSnapshotAttemptRecord | undefined>((resolve, reject) => {
        const tx = database.transaction(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, 'readonly');
        const r = tx.objectStore(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE).get(snapshotId);
        r.onsuccess = () => resolve(r.result);
        r.onerror = () => reject(r.error);
      });
      if (
        !attempt ||
        attempt.shopId !== shopId ||
        attempt.status !== 'incomplete' ||
        attempt.schemaVersion !== 4 ||
        !isOfflineSalesSnapshotMetadata(attempt)
      )
        throw new Error('Incomplete snapshot authority.');
      if (attempt.schemaVersion === 4) {
        const rows = await new Promise<OfflineSalesSnapshotScopedRecord<OfflineSellableBatchSnapshot>[]>((resolve, reject) => {
          const tx = database.transaction(OFFLINE_SALES_SNAPSHOT_BATCHES_STORE, 'readonly');
          const r = tx.objectStore(OFFLINE_SALES_SNAPSHOT_BATCHES_STORE).getAll(snapshotRange(snapshotId));
          r.onsuccess = () => resolve(r.result);
          r.onerror = () => reject(r.error);
        });
        if (
          rows
            .filter((r) => r.snapshotId === snapshotId && r.shopId === shopId)
            // Schema 4 metadata validation above requires a catalog version.
            // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
            .some((r) => !hasOfflineExpiryAuthority(r.entity, attempt.catalogVersion!))
        )
          throw new Error('Incomplete snapshot lot authority.');
      }
      signal?.throwIfAborted();
      await this.promoteSnapshot(database, snapshotId, shopId, completedAt, signal);
    });
  }

  private promoteSnapshot(
    database: IDBDatabase,
    snapshotId: string,
    shopId: string,
    completedAt: string,
    signal?: AbortSignal,
  ): Promise<void> {
    return new Promise<void>((resolve, reject) => {
      const transaction = database.transaction(
        [OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE],
        'readwrite',
      );
      const abort = () => transaction.abort();
      signal?.addEventListener('abort', abort, { once: true });
      const attempts = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE);
      const pointers = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE);

      const getAttempt = attempts.get(snapshotId);
      getAttempt.onerror = () => reject(getAttempt.error);
      getAttempt.onsuccess = () => {
        const attempt = getAttempt.result as OfflineSalesSnapshotAttemptRecord | undefined;
        if (!attempt) {
          reject(new Error('Snapshot attempt not found.'));
          return;
        }

        const updatedAttempt: OfflineSalesSnapshotAttemptRecord = {
          ...attempt,
          status: 'complete',
          completedAt,
        };

        const putAttempt = attempts.put(updatedAttempt);
        putAttempt.onerror = () => reject(putAttempt.error);

        const putPointer = pointers.put({
          shopId,
          usableSnapshotId: snapshotId,
          usableCompletedAt: completedAt,
          lastAttemptSnapshotId: snapshotId,
          lastAttemptStartedAt: attempt.startedAt,
          lastAttemptStatus: 'complete',
        });
        putPointer.onerror = () => reject(putPointer.error);
      };

      transaction.oncomplete = () => {
        signal?.removeEventListener('abort', abort);
        resolve();
      };
      transaction.onabort = () => {
        signal?.removeEventListener('abort', abort);
        reject(transaction.error ?? signal?.reason);
      };
    });
  }

  async markFailed(
    snapshotId: string,
    shopId: string,
    errorCode: string,
    errorMessage: string,
    errorTraceId?: string
  ): Promise<void> {
    if (!snapshotId || !shopId || typeof indexedDB === 'undefined') {
      return;
    }

    return this.withDatabase(async (database) => {
      await new Promise<void>((resolve, reject) => {
        const transaction = database.transaction(
          [OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE],
          'readwrite',
        );
        const attempts = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE);
        const pointers = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE);

        const getAttempt = attempts.get(snapshotId);
        getAttempt.onerror = () => reject(getAttempt.error);
        getAttempt.onsuccess = () => {
          const attempt = getAttempt.result as OfflineSalesSnapshotAttemptRecord | undefined;
          const updatedAttempt: OfflineSalesSnapshotAttemptRecord = {
            snapshotId,
            shopId,
            schemaVersion: attempt?.schemaVersion ?? 1,
            startedAt: attempt?.startedAt ?? new Date().toISOString(),
            status: 'failed',
            errorCode,
            errorMessage,
            ...(errorTraceId ? { errorTraceId } : {}),
          };

          const putAttempt = attempts.put(updatedAttempt);
          putAttempt.onerror = () => reject(putAttempt.error);

          // Do NOT change usable snapshot pointer on failure.
          const getPointer = pointers.get(shopId);
          getPointer.onerror = () => reject(getPointer.error);
          getPointer.onsuccess = () => {
            const pointer = (getPointer.result as OfflineSalesSnapshotShopPointerRecord | undefined) ?? ({ shopId });
            const updatedPointer: OfflineSalesSnapshotShopPointerRecord = {
              ...pointer,
              shopId,
              lastAttemptSnapshotId: snapshotId,
              lastAttemptStartedAt: updatedAttempt.startedAt,
              lastAttemptStatus: 'failed',
            };
            const putPointer = pointers.put(updatedPointer);
            putPointer.onerror = () => reject(putPointer.error);
          };
        };

        transaction.oncomplete = () => resolve();
        transaction.onabort = () => reject(transaction.error);
      });
    });
  }

  async getUsableSnapshotId(shopId: string): Promise<string | null> {
    if (!shopId || typeof indexedDB === 'undefined') {
      return null;
    }

    return this.withDatabase(async (database) => {
      const pointer = await new Promise<OfflineSalesSnapshotShopPointerRecord | undefined>((resolve, reject) => {
        const transaction = database.transaction(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE, 'readonly');
        const request = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE).get(shopId);
        request.onsuccess = () => resolve(request.result as OfflineSalesSnapshotShopPointerRecord | undefined);
        request.onerror = () => reject(request.error);
      });

      return pointer?.stale ? null : pointer?.usableSnapshotId ?? null;
    });
  }

  async getUsableSnapshotInfo(shopId: string): Promise<OfflineUsableSnapshotInfo | null> {
    if (!shopId || typeof indexedDB === 'undefined') {
      return null;
    }

    return this.withDatabase(async (database) => {
      const pointer = await new Promise<OfflineSalesSnapshotShopPointerRecord | undefined>((resolve, reject) => {
        const transaction = database.transaction(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE, 'readonly');
        const request = transaction.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE).get(shopId);
        request.onsuccess = () => resolve(request.result as OfflineSalesSnapshotShopPointerRecord | undefined);
        request.onerror = () => reject(request.error);
      });

      if (pointer?.stale || !pointer?.usableSnapshotId || !pointer.usableCompletedAt) {
        return null;
      }

      const { usableSnapshotId } = pointer;
      const attempt = await new Promise<OfflineSalesSnapshotAttemptRecord | undefined>((resolve, reject) => {
        const tx = database.transaction(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, 'readonly');
        const r = tx.objectStore(OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE).get(usableSnapshotId);
        r.onsuccess = () => resolve(r.result);
        r.onerror = () => reject(r.error);
      });
      return { snapshotId: pointer.usableSnapshotId, completedAt: pointer.usableCompletedAt,
        schemaVersion: attempt?.schemaVersion, businessTimeZoneId: attempt?.businessTimeZoneId, catalogVersion: attempt?.catalogVersion,
        taxProfileRevision: attempt?.taxProfileRevision, gstConversionRevision: attempt?.gstConversionRevision };
    });
  }

  /** Invalidates only future catalog use; retained issued envelopes and shadow reservations are untouched. */
  async invalidateForShop(shopId: string): Promise<void> {
    if (!shopId || typeof indexedDB === 'undefined') return;
    return this.withDatabase(async (db) => {
      await new Promise<void>((resolve, reject) => {
        const tx = db.transaction(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE, 'readwrite');
        const store = tx.objectStore(OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE);
        const r = store.get(shopId);
        r.onsuccess = () => {
          if (r.result) store.put({ ...r.result, stale: true });
        };
        tx.oncomplete = () => resolve();
        tx.onabort = () => reject(tx.error);
      });
    });
  }

  async getUsableBatches(shopId: string): Promise<readonly OfflineSellableBatchSnapshot[]> {
    return await this.readUsableEntities(OFFLINE_SALES_SNAPSHOT_BATCHES_STORE, shopId);
  }

  async getUsableCustomers(shopId: string): Promise<readonly OfflineCustomerLiteSnapshot[]> {
    return await this.readUsableEntities(OFFLINE_SALES_SNAPSHOT_CUSTOMERS_STORE, shopId);
  }

  async getUsableDiscountRules(shopId: string): Promise<readonly OfflineDiscountRuleSnapshot[]> {
    return await this.readUsableEntities(OFFLINE_SALES_SNAPSHOT_DISCOUNT_RULES_STORE, shopId);
  }

  async getUsableServices(shopId: string): Promise<readonly OfflineSellableServiceSnapshot[]> {
    return await this.readUsableEntities(OFFLINE_SALES_SNAPSHOT_SERVICES_STORE, shopId);
  }

  private async readUsableEntities<T>(storeName: string, shopId: string): Promise<readonly T[]> {
    if (!shopId || typeof indexedDB === 'undefined') {
      return [];
    }

    const usableSnapshotId = await this.getUsableSnapshotId(shopId);
    if (!usableSnapshotId) {
      return [];
    }

    return this.withDatabase(async (database) => {
      const all = await new Promise<OfflineSalesSnapshotScopedRecord<T>[]>((resolve, reject) => {
        const transaction = database.transaction(storeName, 'readonly');
        const request = transaction.objectStore(storeName).getAll(snapshotRange(usableSnapshotId));
        request.onsuccess = () => resolve((request.result as OfflineSalesSnapshotScopedRecord<T>[]) ?? []);
        request.onerror = () => reject(request.error);
      });

      return all
        .filter((record) => record.shopId === shopId && record.snapshotId === usableSnapshotId)
        .map((record) => record.entity);
    });
  }

  private async writeEntity<T>(
    storeName: string,
    snapshotId: string,
    shopId: string,
    entityId: string,
    entity: T
  ): Promise<void> {
    if (!snapshotId || !shopId || !entityId || typeof indexedDB === 'undefined') {
      return;
    }

    return this.withDatabase(async (database) => {
      const record: OfflineSalesSnapshotScopedRecord<T> = {
        key: `${snapshotId}::${entityId}`,
        snapshotId,
        shopId,
        entityId,
        entity,
        writtenAt: new Date().toISOString(),
      };

      await new Promise<void>((resolve, reject) => {
        const transaction = database.transaction(storeName, 'readwrite');
        transaction.objectStore(storeName).put(record);
        transaction.oncomplete = () => resolve();
        transaction.onabort = () => reject(transaction.error);
      });
    });
  }
}

@Injectable({ providedIn: 'root' })
export class OfflineSalesSnapshotIndexedDbService extends OfflineSalesSnapshotStore {
  constructor() {
    super();
  }

  // Each invocation owns its connection, even when two streams overlap on this device.
  async openAttempt(controller: AbortController): Promise<OfflineSalesSnapshotStore> {
    const database = await openDatabase();
    if (controller.signal.aborted) {
      database.close();
      controller.signal.throwIfAborted();
    }

    controller.signal.addEventListener('abort', () => database.close(), { once: true });
    database.onversionchange = () => controller.abort();
    database.onclose = () => controller.abort();
    return new OfflineSalesSnapshotStore(database);
  }
}

function openDatabase(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(OFFLINE_SALES_SNAPSHOT_DATABASE_NAME, OFFLINE_SALES_SNAPSHOT_DATABASE_VERSION);
    request.onupgradeneeded = () => configureOfflineSalesSnapshotSchema(request.result);
    request.onsuccess = () => {
      const database = request.result;
      database.onversionchange = () => database.close();
      resolve(database);
    };
    request.onerror = () => reject(request.error);
  });
}
