import { IDBFactory, IDBKeyRange, IDBObjectStore } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  OFFLINE_SALES_SNAPSHOT_DATABASE_NAME,
  OFFLINE_SALES_SNAPSHOT_DATABASE_VERSION,
} from '../../features/sales/utils/offline-sales-snapshot.schema';
import { OfflineSalesSnapshotIndexedDbService } from './offline-sales-snapshot-indexeddb.service';

describe('OfflineSalesSnapshotIndexedDbService snapshot isolation', () => {
  const at = '2026-12-12T00:00:00Z';
  const metadata = { shopId: 'a', schemaVersion: 4, catalogVersion: 1, businessTimeZoneId: 'Asia/Kolkata', startedAt: at };
  const customer = { customerId: '\uffff-last', name: 'A', phoneNumber: '123' };
  let service: OfflineSalesSnapshotIndexedDbService;

  beforeEach(async () => {
    vi.stubGlobal('indexedDB', new IDBFactory());
    vi.stubGlobal('IDBKeyRange', IDBKeyRange);
    service = new OfflineSalesSnapshotIndexedDbService();
    await service.beginAttempt({ ...metadata, snapshotId: 'one' });
    await service.writeCustomer('one', 'a', customer);
    await service.writeCustomer('one', 'b', { ...customer, customerId: 'other-shop' });
    await service.writeCustomer('one::nested', 'a', { ...customer, customerId: 'nested' });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('bounds both promotion and reading and still checks the exact shop and snapshot', async () => {
    const reads = vi.spyOn(IDBObjectStore.prototype, 'getAll');
    await service.markComplete('one', 'a', at);
    expect(await service.getUsableCustomers('a')).toEqual([customer]);
    expect(reads).toHaveBeenCalledTimes(2);
    for (const [range] of reads.mock.calls) {
      expect(range).toBeInstanceOf(IDBKeyRange);
      expect((range as IDBKeyRange).includes('one::' + customer.customerId)).toBe(true);
      expect((range as IDBKeyRange).includes('one-more::id')).toBe(false);
    }
  });

  it('retains the promoted snapshot after a failed download and an aborted promotion', async () => {
    await service.markComplete('one', 'a', at);
    await service.beginAttempt({ ...metadata, snapshotId: 'two' });
    await service.writeCustomer('two', 'a', { ...customer, name: 'B' });
    await service.markFailed('two', 'a', 'network', 'interrupted');
    expect(await service.getUsableCustomers('a')).toEqual([customer]);
    await service.beginAttempt({ ...metadata, snapshotId: 'three' });
    await expect(service.markComplete('three', 'a', at, AbortSignal.abort())).rejects.toMatchObject({ name: 'AbortError' });
    expect(await service.getUsableCustomers('a')).toEqual([customer]);
  });

  it('closes just the aborted attempt when two attempts overlap', async () => {
    const first = new AbortController();
    const second = new AbortController();
    const a = await service.openAttempt(first);
    const b = await service.openAttempt(second);
    try {
      first.abort();
      await expect(a.writeCustomer('one', 'a', customer)).rejects.toMatchObject({ name: 'InvalidStateError' });
      await b.writeCustomer('one', 'a', customer);
      await b.markComplete('one', 'a', at);
      expect(await b.getUsableSnapshotId('a')).toBe('one');
    } finally {
      second.abort();
    }
  });

  it('yields the connection to a schema upgrade in another tab', async () => {
    const controller = new AbortController();
    const attempt = await service.openAttempt(controller);
    await attempt.writeCustomer('one', 'a', customer);

    await new Promise<void>((resolve, reject) => {
      const upgrade = indexedDB.open(OFFLINE_SALES_SNAPSHOT_DATABASE_NAME, OFFLINE_SALES_SNAPSHOT_DATABASE_VERSION + 1);
      upgrade.onblocked = () => reject(new Error('Upgrade blocked by a snapshot connection'));
      upgrade.onerror = () => reject(upgrade.error);
      upgrade.onsuccess = () => {
        upgrade.result.close();
        resolve();
      };
    });

    expect(controller.signal.aborted).toBe(true);
  });
});
