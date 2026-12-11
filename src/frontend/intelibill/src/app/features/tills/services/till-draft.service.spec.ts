import { HttpErrorResponse } from '@angular/common/http';
import { IDBFactory, IDBObjectStore } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TillDraftService } from './till-draft.service';
import { requiredValue } from '../../../../../tests/helpers/required-value';
const owner = { userId: 'u', shopId: 's' };
const draft = {
  payload: {
    expectedVersion: 7,
    reason: 'Duplicate sale',
    goodsRecoveredConfirmed: true,
    cashRefundConfirmed: true,
  },
};
// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('TillDraftService', () => {
  let service: TillDraftService;
  beforeEach(() => {
    vi.stubGlobal('indexedDB', new IDBFactory());
    service = new TillDraftService();
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });
  it('freezes exact request before reload and keeps it after uncertain lookup404', async () => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    const key = requiredValue(a.pending).operationKey;
    await service.settleFailure(owner, 'sale-r', key, new HttpErrorResponse({ status: 0 }), false);
    await service.settleFailure(owner, 'sale-r', key, new HttpErrorResponse({ status: 404 }), true);
    const reloaded = await new TillDraftService().load(owner, 'sale-r');
    expect(requiredValue(requiredValue(reloaded).pending).payload).toEqual(requiredValue(a.pending).payload);
    expect(requiredValue(requiredValue(reloaded).pending).status).toBe('unknown');
    await expect(service.save(owner, 'sale-r', draft, requiredValue(reloaded).revision)).rejects.toThrow();
  });
  it('initial validation preserves editable fields', async () => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    const result = await service.settleFailure(
      owner,
      'sale-r',
      requiredValue(a.pending).operationKey,
      new HttpErrorResponse({ status: 400 }),
      false,
    );
    expect(requiredValue(result.record).pending).toBeNull();
    expect(requiredValue(result.record).draft).toEqual(draft);
  });
  it('later validation cannot unlock a previously uncertain operation', async () => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    await service.markUnknown(owner, 'sale-r', requiredValue(a.pending).operationKey);
    const result = await service.settleFailure(
      owner,
      'sale-r',
      requiredValue(a.pending).operationKey,
      new HttpErrorResponse({ status: 400 }),
      true,
    );
    expect(requiredValue(requiredValue(result.record).pending).status).toBe('unknown');
  });
  it('two tabs claim one request and refuse stale saves', async () => {
    const [a, b] = await Promise.all([
      service.prepare(owner, 'sale-r', draft, 0),
      new TillDraftService().prepare(
        owner,
        'sale-r',
        { ...draft, payload: { ...draft.payload, reason: 'different' } },
        0,
      ),
    ]);
    expect(requiredValue(a.pending).payload).toEqual(requiredValue(b.pending).payload);
    await expect(service.save(owner, 'sale-r', draft, 0)).rejects.toThrow();
  });
  it('confirmation survives another tab cleaning the draft', async () => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    const key = requiredValue(a.pending).operationKey;
    await service.settle(owner, 'sale-r', key, 'confirmed');
    await service.clearConfirmed(owner, 'sale-r', key);
    expect(await service.isConfirmed(owner, 'sale-r', key)).toBe(true);
    await expect(service.claimRecovery(owner, 'sale-r', key, requiredValue(a.pending).payload)).rejects.toThrow();
  });
  it('isolates shops users and action identity', async () => {
    await service.save(owner, 'sale-r', draft, 0);
    expect(await service.load({ ...owner, shopId: 'other' }, 'sale-r')).toBeNull();
    expect(await service.load({ ...owner, userId: 'other' }, 'sale-r')).toBeNull();
    expect(await service.load(owner, 'sale-other')).toBeNull();
  });
  it('storage unavailable refuses prepare before HTTP can send', async () => {
    vi.stubGlobal('indexedDB', undefined);
    await expect(service.prepare(owner, 'sale-r', draft, 0)).rejects.toThrow();
  });
  it.each([403, 409])('keeps uncertainty after later refusal %s', async (status) => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    await service.markUnknown(owner, 'sale-r', requiredValue(a.pending).operationKey);
    const failed = await service.settleFailure(
      owner,
      'sale-r',
      requiredValue(a.pending).operationKey,
      new HttpErrorResponse({ status }),
      false,
    );
    expect(requiredValue(requiredValue(failed.record).pending).operationKey).toBe(requiredValue(a.pending).operationKey);
    expect(failed.outcome).toBe('unknown');
    await expect(service.discard(owner, 'sale-r', requiredValue(failed.record).revision)).rejects.toThrow();
  });
  it('does not let stale responses clear a replacement operation', async () => {
    const a = await service.prepare(owner, 'sale-r', draft, 0);
    const rejected = await service.settle(owner, 'sale-r', requiredValue(a.pending).operationKey, 'rejected');
    const b = await service.prepare(owner, 'sale-r', draft, requiredValue(rejected).revision);
    await service.settle(owner, 'sale-r', requiredValue(a.pending).operationKey, 'confirmed');
    await service.settleFailure(
      owner,
      'sale-r',
      requiredValue(a.pending).operationKey,
      new HttpErrorResponse({ status: 400 }),
      false,
    );
    expect((await service.load(owner, 'sale-r'))?.pending?.operationKey).toBe(
      requiredValue(b.pending).operationKey,
    );
  });
  it('freezes the payload independently of later caller edits', async () => {
    const editable = structuredClone(draft);
    const prepared = await service.prepare(owner, 'sale-r', editable, 0);
    editable.payload.reason = 'Changed in memory';
    expect(requiredValue(prepared.pending).payload['reason']).toBe('Duplicate sale');
    expect((await service.load(owner, 'sale-r'))?.pending?.payload['reason']).toBe(
      'Duplicate sale',
    );
  });
  it('rejects blocked storage before a claim can be used', async () => {
    const request = {} as IDBOpenDBRequest;
    vi.stubGlobal('indexedDB', {
      open: () => {
        queueMicrotask(() => request.onblocked?.({} as IDBVersionChangeEvent));
        return request;
      },
    });
    await expect(service.prepare(owner, 'sale-r', draft, 0)).rejects.toThrow('blocked');
  });
  it('aborts an intent when durable storage runs out of quota', async () => {
    const write = vi.spyOn(IDBObjectStore.prototype, 'put').mockImplementation(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError');
    });
    await expect(service.prepare(owner, 'sale-r', draft, 0)).rejects.toThrow('Quota exceeded');
    write.mockRestore();
    expect(await service.load(owner, 'sale-r')).toBeNull();
  });
  it.each(['save', 'prepare'] as const)(
    'blocks a revision-zero editor %s after another tab confirms and cleans the target',
    async (method) => {
      const untouchedEditor = new TillDraftService();
      expect(await untouchedEditor.load(owner, 'sale-r')).toBeNull();
      const otherTab = new TillDraftService();
      const prepared = await otherTab.prepare(owner, 'sale-r', draft, 0);
      const key = requiredValue(prepared.pending).operationKey;
      await otherTab.settle(owner, 'sale-r', key, 'confirmed');
      await otherTab.clearConfirmed(owner, 'sale-r', key);
      expect(await untouchedEditor.load(owner, 'sale-r')).toBeNull();
      await expect(untouchedEditor[method](owner, 'sale-r', draft, 0)).rejects.toThrow();
      expect(await untouchedEditor.isConfirmed(owner, 'sale-r', key)).toBe(true);
      expect(await untouchedEditor.load(owner, 'sale-r')).toBeNull();
    },
  );
  it('keeps version-two confirmation proofs as a target barrier after upgrading storage', async () => {
    await new Promise<void>((resolve, reject) => {
      const opening = indexedDB.open('intelibill-till-actions', 2);
      opening.onupgradeneeded = () => {
        opening.result.createObjectStore('drafts', { keyPath: ['userId', 'shopId', 'targetId'] });
        const proofs = opening.result.createObjectStore('confirmations', {
          keyPath: ['userId', 'shopId', 'targetId', 'operationKey'],
        });
        proofs.put({ ...owner, targetId: 'sale-r', operationKey: 'old-confirmed-key' });
      };
      opening.onerror = () => reject(opening.error);
      opening.onsuccess = () => {
        opening.result.close();
        resolve();
      };
    });
    await expect(service.prepare(owner, 'sale-r', draft, 0)).rejects.toThrow();
    expect(await service.isConfirmed(owner, 'sale-r', 'old-confirmed-key')).toBe(true);
  });
  it('atomically recovers a prior movement/open across distinct version cycles in competing tabs', async () => {
    const [a, b] = await Promise.all([
      service.prepare(owner, 'cash-movement:d:1', draft, 0),
      new TillDraftService().prepare(
        owner,
        'cash-movement:d:2',
        { payload: { ...draft.payload, reason: 'New session version' } },
        0,
      ),
    ]);
    expect(a.pending?.operationKey).toBe(b.pending?.operationKey);
    expect((await service.list(owner)).filter((x) => x.pending)).toHaveLength(1);
    await service.settle(owner, a.targetId, requiredValue(a.pending).operationKey, 'confirmed');
    const later = await service.prepare(owner, 'cash-movement:d:3', draft, 0);
    expect(later.pending?.operationKey).not.toBe(a.pending?.operationKey);
  });
  it('keeps a stable action target even when a till-name intent cycle contains a colon', async () => {
    const [a, b] = await Promise.all([
      service.prepare(owner, 'create:shop:front:a', draft, 0),
      new TillDraftService().prepare(owner, 'create:shop:back:b', draft, 0),
    ]);
    expect(requiredValue(a.pending).operationKey).toBe(requiredValue(b.pending).operationKey);
    expect((await service.list(owner)).filter((x) => x.pending)).toHaveLength(1);
  });
});
