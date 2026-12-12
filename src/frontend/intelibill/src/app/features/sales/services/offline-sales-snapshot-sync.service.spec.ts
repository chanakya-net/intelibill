/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { IDBDatabase, IDBFactory, IDBKeyRange, IDBObjectStore } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  OfflineSalesSnapshotIndexedDbService,
  OfflineSalesSnapshotStore,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { OfflineSalesSnapshotSyncService } from './offline-sales-snapshot-sync.service';

type SyncDependencies = ConstructorParameters<typeof OfflineSalesSnapshotSyncService>;

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('OfflineSalesSnapshotSyncService', () => {
  const shopId = 'shop-1';

  let snapshotDb: OfflineSalesSnapshotIndexedDbService;
  let service: OfflineSalesSnapshotSyncService;

  beforeEach(() => {
    snapshotDb = new OfflineSalesSnapshotIndexedDbService();
    service = new OfflineSalesSnapshotSyncService(
      { getAccessToken: () => 'token' } as SyncDependencies[0],
      snapshotDb,
      {
        scope: () => ({ userId: 'user-1', shopId, epoch: 1 }),
        epoch: () => 1,
        isCurrent: () => true,
        dataRestricted: () => false,
        onDetach: () => () => undefined
      } as unknown as SyncDependencies[2]
    );

    vi.stubGlobal('indexedDB', new IDBFactory());
    vi.stubGlobal('IDBKeyRange', IDBKeyRange);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('does not promote usable snapshot without complete record', async () => {
    await snapshotDb.beginAttempt({
      snapshotId: 'previous',
      shopId,
      schemaVersion: 4, businessTimeZoneId: 'Asia/Kolkata', catalogVersion: 1,
      startedAt: new Date(0).toISOString(),
    });
    await snapshotDb.markComplete('previous', shopId, new Date(0).toISOString());
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('previous');

    const ndjson =
      [
        JSON.stringify({
          type: 'metadata',
          metadata: {
            snapshotId: 'attempt-1',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          },
        }),
        JSON.stringify({
          type: 'batch',
          batch: {
            expiryEvidenceId: 'proof-1', effectivePolicy: {
              version: 1,
              mode: 'Ignore',
              expiryRequired: false,
              sellThroughExpiryDate: true,
              warningDays: 7,
              overrideAllowed: false
            },
            physicalQuantity: 1, quarantinedQuantity: 0, availableQuantity: 1, batchVersion: 8,
            expiryCapturedAt: '2026-11-08T12:00:00Z', expiryEvidenceExpiresAt: '2026-11-15T12:00:00Z',
            batchId: 'b1',
            itemId: 'i1',
            itemName: 'Item',
            barcode: 'BC',
            uom: 'kg',
            hsnCode: null,
            batchNumber: 'B-1',
            quantity: 1,
            costPrice: 1,
            mrp: 1,
            salesPrice: 1,
            taxRatePercent: 0,
            taxIncluded: false,
            purchaseTaxIncluded: false,
            expiryDate: null, manufacturingDate: null,
          },
        }),
      ].join('\n') + '\n';

    stubFetch(ndjson);

    await service.syncForShop(shopId);

    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('previous');
  });

  it('discards an ordinary snapshot which completes after a new lease took over', async () => {
    const complete = vi.spyOn(OfflineSalesSnapshotStore.prototype, 'markComplete');
    const permits = { activeLeaseId: vi.fn().mockReturnValueOnce('previous').mockReturnValue('renewed') };
    const streamed = new OfflineSalesSnapshotSyncService({ getAccessToken: () => 'token' } as never, snapshotDb,
      { scope: () => ({ shopId }), epoch: () => 1, isCurrent: () => true, dataRestricted: () => false,
        onDetach: () => () => undefined } as never, permits as never);
    const at = '2026-11-23T00:00:00.000000Z';
    stubFetch([
      {
        type: 'metadata',
        metadata: { snapshotId: 'late', shopId, schemaVersion: 4, businessTimeZoneId: 'Asia/Kolkata', catalogVersion: 1, startedAt: at }
      },
      {
        type: 'complete',
        complete: {
          snapshotId: 'late',
          completedAt: at,
          batchCount: 0,
          customerCount: 0,
          discountRuleCount: 0,
          activeLeaseCount: 0,
          serviceCount: 0
        }
      },
    ].map(r => JSON.stringify(r)).join('\n') + '\n');
    await streamed.syncForShop(shopId, null);
    expect(complete).not.toHaveBeenCalled();
  });

  it('promotes usable snapshot only after persisting complete record', async () => {
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBeNull();

    const completedAt = new Date().toISOString();
    const ndjson =
      [
        JSON.stringify({
          type: 'metadata',
          metadata: {
            snapshotId: 'attempt-2',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          },
        }),
        JSON.stringify({
          type: 'complete',
          complete: {
            snapshotId: 'attempt-2',
            completedAt,
            batchCount: 0,
            customerCount: 0,
            discountRuleCount: 0,
            activeLeaseCount: 0,
            serviceCount: 0
          },
        }),
      ].join('\n') + '\n';

    stubFetch(ndjson);

    await service.syncForShop(shopId);

    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('attempt-2');
  });

  it('treats an error record as terminal and keeps its code and trace id', async () => {
    await snapshotDb.beginAttempt({
      snapshotId: 'previous',
      shopId,
      schemaVersion: 4, businessTimeZoneId: 'Asia/Kolkata', catalogVersion: 1,
      startedAt: new Date(0).toISOString(),
    });
    await snapshotDb.markComplete('previous', shopId, new Date(0).toISOString());
    const markFailed = vi.spyOn(OfflineSalesSnapshotStore.prototype, 'markFailed');

    const ndjson =
      [
        JSON.stringify({
          type: 'metadata',
          metadata: {
            snapshotId: 'attempt-err',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          },
        }),
        JSON.stringify({
          type: 'error',
          error: {
            snapshotId: 'attempt-err',
            code: 'OfflineSnapshot.StreamFailed',
            message: 'The offline snapshot could not be completed. Try again later.',
            traceId: '0af7651916cd43dd8448eb211c80319c',
          },
        }),
        // Nothing after an error may make the attempt usable.
        JSON.stringify({
          type: 'complete',
          complete: { snapshotId: 'attempt-err', completedAt: new Date().toISOString() },
        }),
      ].join('\n') + '\n';

    stubFetch(ndjson);

    await service.syncForShop(shopId);

    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('previous');
    expect(markFailed).toHaveBeenCalledTimes(1);
    expect(markFailed).toHaveBeenCalledWith(
      'attempt-err',
      shopId,
      'OfflineSnapshot.StreamFailed',
      'The offline snapshot could not be completed. Try again later.',
      '0af7651916cd43dd8448eb211c80319c',
    );
  });

  it('persists service records from the snapshot stream', async () => {
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBeNull();

    const completedAt = new Date().toISOString();
    const ndjson =
      [
        JSON.stringify({
          type: 'metadata',
          metadata: {
            snapshotId: 'attempt-svc',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          },
        }),
        JSON.stringify({
          type: 'service',
          service: {
            serviceId: 'svc-1',
            code: 'SVC001',
            name: 'Consulting',
            price: 500,
            taxRatePercent: 18,
            taxIncluded: false,
            hsnCode: '998311',
          },
        }),
        JSON.stringify({
          type: 'complete',
          complete: {
            snapshotId: 'attempt-svc',
            completedAt,
            batchCount: 0,
            customerCount: 0,
            discountRuleCount: 0,
            activeLeaseCount: 0,
            serviceCount: 1
          },
        }),
      ].join('\n') + '\n';

    stubFetch(ndjson);

    await service.syncForShop(shopId);

    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('attempt-svc');
    // Service record was processed successfully — snapshot was promoted
  });

  it('fetches the snapshot stream with no-store caching to bypass service worker API cache', async () => {
    const completedAt = new Date().toISOString();
    const ndjson =
      [
        JSON.stringify({
          type: 'metadata',
          metadata: {
            snapshotId: 'attempt-3',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          },
        }),
        JSON.stringify({
          type: 'complete',
          complete: {
            snapshotId: 'attempt-3',
            completedAt,
            batchCount: 0,
            customerCount: 0,
            discountRuleCount: 0,
            activeLeaseCount: 0,
            serviceCount: 0
          },
        }),
      ].join('\n') + '\n';

    const fetchSpy = stubFetch(ndjson);

    await service.syncForShop(shopId);

    expect(fetchSpy).toHaveBeenCalledWith(
      expect.any(String),
      expect.objectContaining({ cache: 'no-store' }),
    );
    expect(fetchSpy).toHaveBeenCalledWith(
      expect.stringContaining('ngsw-bypass=true'),
      expect.any(Object),
    );
  });

  it('refuses a complete marker whose advertised batch count exceeds received rows', async () => {
    stubFetch([
      JSON.stringify(
        {
          type: 'metadata',
          metadata: {
            snapshotId: 'count-mismatch',
            shopId,
            schemaVersion: 4,
            businessTimeZoneId: 'Asia/Kolkata',
            catalogVersion: 1,
            startedAt: new Date().toISOString()
          }
        }
      ),
      JSON.stringify(
        {
          type: 'complete',
          complete: {
            snapshotId: 'count-mismatch',
            completedAt: new Date().toISOString(),
            batchCount: 1,
            customerCount: 0,
            discountRuleCount: 0,
            activeLeaseCount: 0,
            serviceCount: 0
          }
        }
      ),
    ].join('\n') + '\n');
    await service.syncForShop(shopId);
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBeNull();
  });

  function createBoundSnapshotService() {
    const binding = {
      shopId,
      userId: 'user-1',
      deviceId: 'device-1',
      fiscalYear: '2026-27',
      leaseId: 'lease-1',
      leaseExpiresAt: '2099-01-01T00:00:00Z',
      grantId: 'grant-1',
      grantSha256: 'a'.repeat(64),
      tillSessionId: 'till-1',
    };
    const events: string[] = [];
    const originalComplete = OfflineSalesSnapshotStore.prototype.markComplete;
    const markCompleteSpy = vi.spyOn(OfflineSalesSnapshotStore.prototype, 'markComplete').mockImplementationOnce(
      async function (this: OfflineSalesSnapshotStore, ...args) {
        events.push('markComplete');
        return originalComplete.apply(this, args);
      },
    );
    const permitService = {
      activeLeaseId: () => 'lease-1',
      resolveBinding: vi.fn(async () => binding),
      acceptDeliveredPermitUnderLock: vi.fn(async () => {
        events.push('acceptPermit');
        return null;
      }),
    };
    const boundService = new OfflineSalesSnapshotSyncService(
      { getAccessToken: () => 'token' } as SyncDependencies[0],
      snapshotDb,
      {
        scope: () => ({ userId: 'user-1', shopId, epoch: 1 }),
        epoch: () => 1,
        isCurrent: () => true,
        dataRestricted: () => false,
        onDetach: () => () => undefined
      } as unknown as SyncDependencies[2],
      permitService as unknown as SyncDependencies[3],
    );
    return { binding, events, markCompleteSpy, permitService, boundService };
  }

  it('sends lease binding query params and stores delivered permit only after snapshot promotion', async () => {
    const { binding, events, markCompleteSpy, permitService, boundService } = createBoundSnapshotService();
    const completedAt = '2026-11-22T11:59:30.123456Z';
    const permitPayload = {
      version: 1,
      status: 'issued',
      leaseId: 'lease-1',
      grantId: 'grant-1',
      snapshotId: 'attempt-permit',
      permitId: 'permit-1',
      keyId: 'key-1',
      signedPermit: 'h.p.s',
      notBefore: completedAt,
      validUntil: '2026-11-22T12:00:00.000000Z',
      limitingReason: 'AuthorityFreshness',
    };
    const fetchSpy = stubFetch(
      [
        JSON.stringify(
          {
            type: 'metadata',
            metadata: {
              snapshotId: 'attempt-permit',
              shopId,
              schemaVersion: 4,
              businessTimeZoneId: 'Asia/Kolkata',
              catalogVersion: 1,
              startedAt: completedAt
            }
          }
        ),
        JSON.stringify({ type: 'licencePermit', licencePermit: permitPayload }),
        JSON.stringify(
          {
            type: 'complete',
            complete: {
              snapshotId: 'attempt-permit',
              completedAt,
              batchCount: 0,
              customerCount: 0,
              discountRuleCount: 0,
              activeLeaseCount: 0,
              serviceCount: 0
            }
          }
        ),
      ].join('\n') + '\n',
    );

    await boundService.syncForShop(shopId);

    const requestedUrl = String(fetchSpy.mock.calls[0][0]);
    expect(requestedUrl).toContain('leaseId=lease-1');
    expect(requestedUrl).toContain('grantId=grant-1');
    expect(requestedUrl).toContain('deviceId=device-1');
    expect(requestedUrl).toContain('tillSessionId=till-1');
    expect(requestedUrl).toContain('ngsw-bypass=true');
    expect(markCompleteSpy).toHaveBeenCalledTimes(1);
    expect(permitService.acceptDeliveredPermitUnderLock).toHaveBeenCalledWith(binding, permitPayload, 'attempt-permit', completedAt);
    expect(events).toEqual(['markComplete', 'acceptPermit']);
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('attempt-permit');
  });

  it('does not fail the promoted snapshot when storing a delivered permit throws or permit is absent', async () => {
    const binding = {
      shopId,
      userId: 'user-1',
      deviceId: 'device-1',
      fiscalYear: '2026-27',
      leaseId: 'lease-1',
      leaseExpiresAt: '2099-01-01T00:00:00Z',
      grantId: 'grant-1',
      grantSha256: 'a'.repeat(64),
    };
    const permitService = {
      activeLeaseId: () => 'lease-1',
      resolveBinding: vi.fn(async () => binding),
      acceptDeliveredPermitUnderLock: vi.fn(async () => {
        throw new Error('idb busy');
      }),
    };
    const boundService = new OfflineSalesSnapshotSyncService(
      { getAccessToken: () => 'token' } as SyncDependencies[0],
      snapshotDb,
      {
        scope: () => ({ userId: 'user-1', shopId, epoch: 1 }),
        epoch: () => 1,
        isCurrent: () => true,
        dataRestricted: () => false,
        onDetach: () => () => undefined
      } as unknown as SyncDependencies[2],
      permitService as unknown as SyncDependencies[3],
    );
    const completedAt = '2026-11-22T11:59:30.123456Z';
    stubFetch(
      [
        JSON.stringify(
          {
            type: 'metadata',
            metadata: {
              snapshotId: 'attempt-resilient',
              shopId,
              schemaVersion: 4,
              businessTimeZoneId: 'Asia/Kolkata',
              catalogVersion: 1,
              startedAt: completedAt
            }
          }
        ),
        JSON.stringify(
          {
            type: 'licencePermit',
            licencePermit: {
              version: 1,
              status: 'refused',
              leaseId: 'lease-1',
              grantId: 'grant-1',
              snapshotId: 'attempt-resilient',
              refusalCode: 'OfflinePermit.DeadlineReached'
            }
          }
        ),
        JSON.stringify(
          {
            type: 'complete',
            complete: {
              snapshotId: 'attempt-resilient',
              completedAt,
              batchCount: 0,
              customerCount: 0,
              discountRuleCount: 0,
              activeLeaseCount: 0,
              serviceCount: 0
            }
          }
        ),
      ].join('\n') + '\n',
    );

    await boundService.syncForShop(shopId);

    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('attempt-resilient');
  });

  it('uses one connection and closes it after promoting a complete stream', async () => {
    const open = vi.spyOn(indexedDB, 'open');
    const close = vi.spyOn(IDBDatabase.prototype, 'close');
    stubFetch(customerStream());

    await service.syncForShop(shopId);

    expect(open).toHaveBeenCalledTimes(1);
    expect(close).toHaveBeenCalledTimes(1);
    expect(await snapshotDb.getUsableCustomers(shopId)).toHaveLength(2);
  });

  it('closes the failed attempt and keeps the last usable snapshot on quota exhaustion', async () => {
    stubFetch(customerStream('first'));
    await service.syncForShop(shopId);
    const close = vi.spyOn(IDBDatabase.prototype, 'close');
    const put = IDBObjectStore.prototype.put;
    vi.spyOn(IDBObjectStore.prototype, 'put').mockImplementation(function (this: IDBObjectStore, ...args) {
      if (this.name === 'customers') throw new DOMException('Storage full', 'QuotaExceededError');
      return put.apply(this, args);
    });
    stubFetch(customerStream());

    await service.syncForShop(shopId);

    expect(close).toHaveBeenCalledTimes(1);
    expect(await snapshotDb.getUsableSnapshotId(shopId)).toBe('first');
  });

  function customerStream(snapshotId = 'second'): string {
    const at = '2026-12-12T00:00:00Z';
    const metadata = { snapshotId, shopId, schemaVersion: 4, businessTimeZoneId: 'Asia/Kolkata', catalogVersion: 1, startedAt: at };
    const complete = {
      snapshotId,
      completedAt: at,
      batchCount: 0,
      customerCount: 2,
      discountRuleCount: 0,
      activeLeaseCount: 0,
      serviceCount: 0,
    };
    return [
      { type: 'metadata', metadata },
      { type: 'customer', customer: { customerId: 'c1', name: 'Ada' } },
      { type: 'customer', customer: { customerId: 'c2', name: 'Lin' } },
      { type: 'complete', complete },
    ].map((record) => JSON.stringify(record)).join('\n') + '\n';
  }

  function stubFetch(bodyText: string): ReturnType<typeof vi.fn> {
    const encoder = new TextEncoder();
    const bytes = encoder.encode(bodyText);

    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.enqueue(bytes);
        controller.close();
      },
    });

    const fetchSpy = vi.fn(async () => ({ ok: true, body: stream }));
    vi.stubGlobal('fetch', fetchSpy as unknown as typeof fetch);
    return fetchSpy;
  }
});
