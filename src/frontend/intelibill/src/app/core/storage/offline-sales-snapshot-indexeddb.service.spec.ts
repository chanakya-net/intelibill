import { IDBFactory, IDBKeyRange, IDBObjectStore } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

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
});
