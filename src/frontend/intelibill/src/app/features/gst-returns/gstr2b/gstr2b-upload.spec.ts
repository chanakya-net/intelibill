import { expect, it } from 'vitest';
import * as upload from './gstr2b-upload';

const saved = new Map<string, string>();
const storage = {
  getItem: (key: string) => saved.get(key) ?? null,
  setItem: (key: string, value: string) => saved.set(key, value),
  removeItem: (key: string) => saved.delete(key),
};

const owner = { shopId: 'shop', userId: 'user' };

it('keeps an identical upload operation key after reselecting the exact file', async () => {
  const portal = '{ "data": {"rtnprd":"112026","val":9007199254740993} }';
  const first = await upload.prepareGstr2bImport(storage, owner, '2026-11', null, portal);
  const retry = await upload.prepareGstr2bImport(storage, { ...owner }, '2026-11', null, portal);
  expect(first).toEqual(retry);
  expect(first.body.endsWith(`"document":${portal}}`)).toBe(true);
});

it('uses a different key for another shop or document', async () => {
  const original = await upload.prepareGstr2bImport(storage, owner, '2026-11', null, '{}');
  const otherShop = await upload.prepareGstr2bImport(storage, { ...owner, shopId: 'other' }, '2026-11', null, '{}');
  const otherDocument = await upload.prepareGstr2bImport(storage, owner, '2026-11', null, '{ }');
  expect(original.operationId).not.toBe(otherShop.operationId);
  expect(original.operationId).not.toBe(otherDocument.operationId);
});

it('rejects a portal statement for a different selected month', () => {
  expect(upload.validateGstr2bUpload('statement.json', '{"data":{"rtnprd":"102026"}}', '2026-11'))
    .toBe('apiErrors.gstr2b.PeriodMismatch');
});

it('uses a new operation when intentionally importing a prior file after another version', async () => {
  const raw = '{"data":{"rtnprd":"112026"}}';
  const original = await upload.prepareGstr2bImport(storage, owner, '2026-11', null, raw);
  upload.settleGstr2bUpload(storage, original);
  const latest = await upload.prepareGstr2bImport(storage, owner, '2026-11', 'version-2', raw);
  expect(latest.operationId).not.toBe(original.operationId);
  upload.settleGstr2bUpload(storage, latest);
});

it('reuses an unconfirmed upload after refresh advances the visible current version', async () => {
  const raw = '{"data":{"rtnprd":"112026","marker":"statement contents"}}';
  const sent = await upload.prepareGstr2bImport(storage, owner, '2026-11', 'version-1', raw);
  const retry = await upload.prepareGstr2bImport(storage, { ...owner }, '2026-11', 'version-2', raw);
  expect(retry.operationId).toBe(sent.operationId);
  expect(retry.body).toBe(sent.body);
  expect(storage.getItem(retry.storageKey)).toBe(sent.operationId);
  expect(retry.storageKey).not.toContain('statement contents');
  upload.settleGstr2bUpload(storage, retry);
});
