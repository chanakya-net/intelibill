import { requiredValue } from '../../helpers/required-value';
import { expect, type Page, type Route } from '@playwright/test';
import { session } from './purchase-receiving-server';
import type {
  PurchaseReceiptDetail,
  SupplierReturnDetail,
  SupplierReturnDraftRecord,
} from '../../../src/app/features/supplier-returns/services/supplier-return.models';

export const RECEIPT = 'receipt-one';
export const RETURN = 'return-one';
export const json = (route: Route, value: unknown, status = 200) =>
  route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(value) });
export const receipt = (id = RECEIPT): PurchaseReceiptDetail => ({
  receiptValueId: id,
  inventoryBatchId: 'batch-' + id,
  itemId: 'item-one',
  supplierId: 'supplier-one',
  purchaseOrderReceiptLineId: null,
  batchNumber: 'Lot A',
  itemName: 'Frozen rice',
  uqc: 'NOS',
  quantityScale: 0,
  receiptVersion: 10,
  batchVersion: 10,
  receivedQuantity: 10,
  availableQuantity: 6,
  returnedQuantity: 0,
  reversedQuantity: 0,
  netRetainedQuantity: 10,
  returnableQuantity: 6,
  effectiveTotalCost: 1000,
  returnCreditAmount: 0,
  allocatedPaymentAmount: 1000,
  netPayableAmount: 1000,
  outstandingAmount: 0,
  supplierCreditAmount: 0,
  suggestedCreditAmount: 300,
  isVoided: false,
  reversalEligibilityReasons: ['Inventory.BatchConsumed'],
  returns: [],
  reversals: [],
});
export const returned = (): SupplierReturnDetail => ({
  returnId: RETURN,
  supplierId: 'supplier-one',
  returnNumber: 'SR-FROZEN-1',
  status: 'PendingSupplierCredit',
  version: 11,
  reason: 'Damaged packaging',
  shippedAt: '2026-11-07T12:00:00Z',
  businessDate: '2026-11-07',
  businessTimeZoneId: 'Asia/Kolkata',
  shopName: 'Frozen shop',
  supplierName: 'Frozen supplier',
  credit: null,
  lines: [
    {
      returnLineId: 'line-one',
      receiptValueId: RECEIPT,
      inventoryBatchId: 'batch-one',
      itemId: 'item-one',
      purchaseOrderReceiptLineId: null,
      quantity: 3,
      proposedCreditAmount: 300,
      receivedQuantity: 10,
      effectiveTotalCost: 1000,
      itemName: 'Frozen rice',
      uqc: 'NOS',
      sourceReference: 'Supplier bill',
      stockTransactionId: 'movement-one',
      acceptedAmount: null,
      supplierLedgerEntryId: null,
    },
  ],
});
export async function setup(page: Page, role = 'Owner') {
  const value = session();
  value.shops.forEach((x) => (x.role = role));
  await page.route('**/api/supplier-returns/preview', (route) => {
    const input = route.request().postDataJSON();
    return json(route, {
      lines: input.lines.map((line: { receiptValueId: string; quantity: number }) => ({
        ...receipt(line.receiptValueId),
        suggestedCreditAmount: line.quantity * 100,
      })),
    });
  });
  await page.addInitScript(
    (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
    value,
  );
}

export async function chooseReversal(page: Page, name = 'Reverse receipt lot') {
  const button = page.getByRole('button', { name, exact: true });
  await button.click();
  await expect(button).toHaveAttribute('aria-pressed', 'true');
  await expect(button).toBeEnabled();
}

export async function mockFrozenShipmentOutcome(page: Page) {
  await setup(page);
  const requests: string[] = [];
  let suspended = false;
  let released = false;
  let matched = false;
  let key = '';
  await page.route('**/api/licensing/shops/*/trading-authority', (route) =>
    json(
      route,
      {
        code: suspended && !released ? 'Licence.SecuritySuspended' : 'Licence.Expired',
        enforced: true,
      },
      403,
    ),
  );
  await page.route('**/api/purchase-receipts/**', (route) =>
    json(
      route,
      suspended && !released
        ? { code: 'Licence.SecuritySuspended' }
        : { ...receipt(), returnableQuantity: released ? 0 : 6 },
      suspended && !released ? 403 : 200,
    ),
  );
  await page.route('**/api/supplier-returns', (route) => {
    requests.push(route.request().method());
    key = route.request().postDataJSON().operationKey;
    return route.abort('connectionfailed');
  });
  await page.route('**/api/supplier-returns/' + RETURN, (route) => json(route, returned()));
  await page.route('**/api/financial-operations/**', (route) => {
    requests.push(route.request().method());
    expect(route.request().url()).toContain('/supplier-return/' + key);
    if (!released) {
      suspended = true;
      return json(route, { code: 'Licence.SecuritySuspended' }, 403);
    }
    return json(route, {
      operationType: 'supplier-return',
      operationKey: key,
      targetId: matched ? 'supplier-one' : 'different-supplier',
      response: returned(),
    });
  });
  return {
    requests,
    release: () => {
      released = true;
    },
    match: () => {
      matched = true;
    },
  };
}

export const REVIEW_RECEIPT_A = 'a1000000-0000-4000-8000-000000000001';
export const REVIEW_RECEIPT_B = 'b1000000-0000-4000-8000-000000000002';
export const reversalOutcome = (id: string) => ({
  lots: [
    {
      reversalId: 'reversal-one',
      receiptValueId: id,
      quantity: 10,
      effectiveAmount: 1000,
      stockTransactionId: 'reversal-movement',
      supplierLedgerEntryId: 'reversal-ledger',
      reversedAt: '2026-11-07T13:00:00Z',
      reason: 'Incorrect delivery',
    },
  ],
});

export async function openUncertainReversal(page: Page, origin: string, id: string) {
  page.setDefaultTimeout(5000);
  await setup(page);
  const posts: string[] = [];
  let key = '';
  await routeReviewReceipt(page, (route, path) => {
    posts.push(path);
    key = route.request().postDataJSON().operationKey;
    return route.abort('connectionfailed');
  });
  await page.goto(`${origin}/purchase-receipts/${id}`);
  await chooseReversal(page);
  const reason = page.getByRole('textbox', { name: 'Reason', exact: true });
  await reason.fill('Incorrect delivery');
  await reason.press('Tab');
  await page.getByRole('button', { name: 'Confirm full receipt reversal' }).click();
  const recover = page.getByRole('button', { name: 'Check / retry saved operation' });
  await expect(recover).toBeEnabled();
  await expect.poll(() => posts.length).toBe(1);
  return { recover, posts, key: () => key };
}

export function routeReviewReceipt(page: Page, post: (route: Route, path: string) => Promise<void>) {
  return page.route('**/api/purchase-receipts/**', (route) => {
    const path = new URL(route.request().url()).pathname;
    if (route.request().method() === 'POST') return post(route, path);
    const target = requiredValue(path.split('/').pop()).toLowerCase();
    return json(route, {
      ...receipt(target),
      batchNumber: target === REVIEW_RECEIPT_A ? 'Review lot A' : 'Review lot B',
      reversalEligibilityReasons: [],
    });
  });
}

export async function storedSupplierReturnIntent(page: Page, storageTarget: string) {
  return (await storedSupplierReturnDraft(page, storageTarget))?.pending ?? null;
}

export async function storedSupplierReturnDraft(page: Page, storageTarget: string) {
  return page.evaluate(async (target) => {
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const open = indexedDB.open('intelibill-supplier-returns', 2);
      open.onsuccess = () => resolve(open.result);
      open.onerror = () => reject(open.error);
    });
    try {
      return await new Promise<SupplierReturnDraftRecord | null>((resolve, reject) => {
        const request = db.transaction('drafts').objectStore('drafts').getAll();
        request.onsuccess = () =>
          resolve(request.result.find((value) => value.targetId === target) ?? null);
        request.onerror = () => reject(request.error);
      });
    } finally {
      db.close();
    }
  }, storageTarget);
}

export const canonicalReversal = 'reversal:' + REVIEW_RECEIPT_A;
export const uppercaseReversal = 'reversal:' + REVIEW_RECEIPT_A.toUpperCase();

export async function seedLegacyReversal(page: Page, original: SupplierReturnDraftRecord) {
  await page.evaluate(
    async ({ original, canonicalReversal, uppercaseReversal }) => {
      const db = await new Promise<IDBDatabase>((resolve, reject) => {
        const request = indexedDB.open('intelibill-supplier-returns', 2);
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
      });
      try {
        await new Promise<void>((resolve, reject) => {
          const tx = db.transaction('drafts', 'readwrite');
          tx.oncomplete = () => resolve();
          tx.onabort = () => reject(tx.error);
          const drafts = tx.objectStore('drafts');
          drafts.put({ ...original, targetId: uppercaseReversal });
          drafts.put({
            ...original,
            targetId: canonicalReversal,
            pending: null,
            draft: {
              ...original.draft,
              payload: { ...original.draft.payload, reason: 'Editable shadow' },
            },
          });
        });
      } finally {
        db.close();
      }
    },
    { original, canonicalReversal, uppercaseReversal },
  );
}

export async function expectFrozenReversal(page: Page, reason: string) {
  await expect(page.getByRole('button', { name: 'Check / retry saved operation' })).toBeEnabled();
  const editor = page.getByRole('textbox', { name: 'Reason', exact: true });
  await expect(editor).toHaveValue(reason);
  await expect(editor).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Confirm full receipt reversal' })).toBeDisabled();
}
