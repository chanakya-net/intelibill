import { writeEvidence } from './evidence';
import { requiredValue } from '../../helpers/required-value';
import { expect, type Route, type Page, type BrowserContext, type TestInfo } from '@playwright/test';
import {
  setup,
  returned,
  receipt,
  json,
  RETURN,
  RECEIPT,
  reversalOutcome,
  chooseReversal,
  mockFrozenShipmentOutcome,
  openUncertainReversal,
  REVIEW_RECEIPT_A,
  storedSupplierReturnIntent,
  canonicalReversal,
  uppercaseReversal,
  expectFrozenReversal,
  storedSupplierReturnDraft,
  seedLegacyReversal,
  routeReviewReceipt,
  REVIEW_RECEIPT_B,
} from './supplier-return.helpers';

export async function installShipmentRoutes(page: Page) {
  let doc = returned();
  let lot = receipt();
  await page.route('**/api/purchase-receipts/**', (r) => json(r, lot));
  await page.route('**/api/supplier-returns**', async (r) => {
    if (r.request().url().endsWith('/preview'))
      return json(r, {
        lines: r
          .request()
          .postDataJSON()
          .lines.map((line: { receiptValueId: string; quantity: number }) => ({
            ...receipt(line.receiptValueId),
            suggestedCreditAmount: line.quantity * 100,
          })),
      });
    if (r.request().method() === 'POST' && r.request().url().endsWith('/credit')) {
      doc = {
        ...doc,
        status: 'CreditAccepted',
        credit: {
          creditId: 'credit',
          acceptedAt: '2026-11-07T13:00:00Z',
          businessDate: '2026-11-07',
          acceptedBy: 'owner',
          reason: 'Supplier agreed',
          supplierReference: 'AGREE-1',
        },
        lines: doc.lines.map((l) => ({
          ...l,
          acceptedAmount: 300,
          supplierLedgerEntryId: 'ledger',
        })),
      };
      lot = {
        ...lot,
        availableQuantity: 3,
        returnedQuantity: 3,
        netRetainedQuantity: 7,
        returnCreditAmount: 300,
        netPayableAmount: 700,
        supplierCreditAmount: 300,
        returns: [doc],
      };
      return json(r, doc);
    }
    if (r.request().url().endsWith('/preview'))
      return json(r, {
        lines: r
          .request()
          .postDataJSON()
          .lines.map((line: { receiptValueId: string; quantity: number }) => ({
            ...receipt(line.receiptValueId),
            suggestedCreditAmount: line.quantity * 100,
          })),
      });
    if (r.request().method() === 'POST') {
      const body = r.request().postDataJSON();
      expect(body.creditAccepted).toBe(false);
      expect(body.lines[0].quantity).toBe(3);
      lot = {
        ...lot,
        returns: [doc],
        availableQuantity: 3,
        returnedQuantity: 3,
        netRetainedQuantity: 7,
      };
      return json(r, doc);
    }
    return json(
      r,
      r
        .request()
        .url()
        .endsWith('/' + RETURN)
        ? doc
        : [doc],
    );
  });
}

export async function installCreditRoutes(page: Page, isSuspended: () => boolean) {
  const lot = (id: string) => ({
    ...receipt(id),
    batchNumber: id === RECEIPT ? 'Lot A' : 'Lot B',
  });
  await page.route('**/api/licensing/shops/*/trading-authority', (route) =>
    json(
      route,
      { code: isSuspended() ? 'Licence.SecuritySuspended' : 'Licence.Expired', enforced: true },
      403,
    ),
  );
  await page.route('**/api/purchase-receipts/**', (route) => {
    const id = requiredValue(route.request().url().split('/').pop());
    return json(route, lot(id));
  });
  await page.route('**/api/supplier-returns/preview', (route) =>
    json(route, {
      lines: route
        .request()
        .postDataJSON()
        .lines.map((line: { receiptValueId: string; quantity: number }) => ({
          ...lot(line.receiptValueId),
          suggestedCreditAmount: line.quantity * 100,
        })),
    }),
  );
  await page.route('**/api/supplier-returns/' + RETURN, (route) => json(route, returned()));
}

export async function checkPendingApprovals(page: Page, server: { origin: string }) {
  await setup(page);
  const queries: URL[] = [];
  let delayedSize: Route | undefined;
  const older = { ...returned(), returnId: 'older-return', returnNumber: 'SR-OLDER-PENDING' };
  const returns = [
    ...Array.from({ length: 20 }, (_, index) => ({ ...returned(), returnId: `r-${index}`, returnNumber: `SR-${index}` })),
    older,
  ];
  await page.route('**/api/supplier-returns/older-return', (route) => json(route, older));
  await page.route('**/api/supplier-returns/page?*', (route) => {
    const url = new URL(route.request().url());
    queries.push(url);
    const pageNumber = Number(url.searchParams.get('page'));
    const pageSize = Number(url.searchParams.get('pageSize'));
    const search = url.searchParams.get('search');
    if (pageSize === 50 && !search) {
      delayedSize = route;
      return;
    }
    if (search === 'Failed search') {
      return json(route, { code: 'Test.Unavailable' }, 503);
    }
    const matches = search ? [older] : returns;
    return json(route, {
      items: matches.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
      totalCount: matches.length,
      pageNumber,
      pageSize,
    });
  });
  await page.goto(`${server.origin}/supplier-returns?supplierId=supplier-one`);
  await page.getByRole('button', { name: 'Pending supplier credit', exact: true }).click();
  await page.getByRole('button', { name: 'Next', exact: true }).click();
  const olderLink = page.getByRole('link', { name: older.returnNumber, exact: true });
  await expect(olderLink).toBeVisible();
  await expect(page.getByRole('link', { name: 'SR-0', exact: true })).toHaveCount(0);

  await page.getByRole('button', { name: 'Previous', exact: true }).click();
  await expect(olderLink).toHaveCount(0);
  const rowsPerPage = page.getByRole('combobox', { name: 'Rows per page' });
  await rowsPerPage.selectOption('50');
  await expect.poll(() => !!delayedSize).toBe(true);
  const searchbox = page.getByRole('searchbox');
  await searchbox.fill('Failed search');
  await expect(page.getByRole('alert')).toBeVisible();
  const delayed = delayedSize;
  if (!delayed) throw new Error('Expected the page-size response to be delayed');
  await json(delayed, { items: returns, totalCount: returns.length, pageNumber: 1, pageSize: 50 });
  await expect(page.getByRole('link', { name: 'SR-0', exact: true })).toHaveCount(0);
  await expect(rowsPerPage).toHaveValue('50');

  await searchbox.fill('SR-OLDER-PENDING');
  await expect(olderLink).toBeVisible();
  await expect(page.getByRole('button', { name: 'Next', exact: true })).toBeDisabled();
  await expect(page.getByRole('link', { name: 'SR-0', exact: true })).toHaveCount(0);
  await olderLink.click();
  await expect(page.getByRole('heading', { name: 'Accept supplier credit', exact: true })).toBeVisible();

  const secondPage = queries.find((url) => url.searchParams.get('page') === '2');
  expect(secondPage?.searchParams.get('supplierId')).toBe('supplier-one');
  expect(secondPage?.searchParams.get('status')).toBe('PendingSupplierCredit');
  const search = queries.find((url) => url.searchParams.has('search'));
  expect(search?.searchParams.get('page')).toBe('1');
  expect(search?.searchParams.get('pageSize')).toBe('50');
}

export async function checkFrozenCompletion(page: Page, server: { origin: string }, info: TestInfo) {
  const outcome = await mockFrozenShipmentOutcome(page);
  const { requests } = outcome;
  await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  await page.getByRole('spinbutton', { name: /Quantity/ }).fill('3');
  await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Damaged packaging');
  await page.getByRole('button', { name: 'Record supplier shipment', exact: true }).last().click();
  const recover = page.getByRole('button', { name: 'Check / retry saved operation' });
  await expect(recover).toBeEnabled();
  await recover.click();
  await expect(
    page.getByText('Security suspension is enforced for this shop.', { exact: true }).last(),
  ).toBeVisible();
  await expect(page.getByText('Frozen rice', { exact: true })).toHaveCount(0);
  expect(requests).toEqual(['POST', 'GET']);
  await page.reload();
  // ProtectedHistoryAccess keeps the standalone shop-data route hidden while security suspension remains in force.
  await expect(page.getByTestId('shop-data-restricted')).toHaveText('Security suspension is enforced for this shop.');
  await expect(page.getByText('Frozen rice', { exact: true })).toHaveCount(0);
  await expect(recover).toHaveCount(0);
  await page.screenshot({ path: info.outputPath('supplier-return-suspended.png') });

  outcome.release();
  const authorityRefresh = page.waitForResponse((res) => res.url().endsWith('/trading-authority'));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await authorityRefresh;
  await expect(recover).toBeEnabled();
  await recover.click();
  await expect.poll(() => requests).toEqual(['POST', 'GET', 'GET']);
  await expect(recover).toBeEnabled();
  outcome.match();
  await recover.click();
  await expect(page).toHaveURL(new RegExp('/supplier-returns/' + RETURN));
  await expect(page.getByRole('heading', { name: 'Supplier return reference' })).toBeVisible();
  expect(requests).toEqual(['POST', 'GET', 'GET', 'GET']);
  writeEvidence(
    'Outcome requests: POST, GET denied, GET mismatched, GET matched. No additional POST.',
  );
  await page.screenshot({ path: info.outputPath('supplier-return-recovered.png') });
}

export async function checkLowercaseRecovery(page: Page, server: { origin: string }, info: TestInfo) {
  const { posts, key } = await openUncertainReversal(page, server.origin, REVIEW_RECEIPT_A.toUpperCase());
  const before =
    (await storedSupplierReturnIntent(page, canonicalReversal)) ??
    (await storedSupplierReturnIntent(page, uppercaseReversal));
  await page.goto(`${server.origin}/purchase-receipts/${REVIEW_RECEIPT_A}`);
  await expectFrozenReversal(page, 'Incorrect delivery');
  expect(before?.operationKey).toBe(key());
  expect(await storedSupplierReturnIntent(page, canonicalReversal)).toEqual(before);
  expect(posts).toHaveLength(1);
  await page.screenshot({ path: info.outputPath('modify-2-lowercase-recovery.png') });
}

export async function checkLegacyPendingDraft(page: Page, server: { origin: string }, context: BrowserContext) {
  const { posts, key } = await openUncertainReversal(page, server.origin, REVIEW_RECEIPT_A);
  const original = requiredValue((await storedSupplierReturnDraft(page, canonicalReversal)));
  await seedLegacyReversal(page, original);
  const second = await context.newPage();
  await setup(second);
  await routeReviewReceipt(second, (route, path) => {
    posts.push(path);
    return route.abort('connectionfailed');
  });
  await Promise.all([
    page.goto(`${server.origin}/purchase-receipts/${REVIEW_RECEIPT_A}`),
    second.goto(`${server.origin}/purchase-receipts/${REVIEW_RECEIPT_A.toUpperCase()}`),
  ]);
  await Promise.all([
    expectFrozenReversal(page, 'Incorrect delivery'),
    expectFrozenReversal(second, 'Incorrect delivery'),
  ]);
  expect(original.pending?.operationKey).toBe(key());
  const retryBodies: unknown[] = [];
  await second.route('**/api/financial-operations/**', (route) => {
    expect(route.request().url()).toContain(key());
    return json(route, { code: 'Operation.NotFound' }, 404);
  });
  await second.route('**/api/purchase-receipts/*/reversal', (route) => {
    retryBodies.push(route.request().postDataJSON());
    return route.abort('connectionfailed');
  });
  await second.getByRole('button', { name: 'Check / retry saved operation' }).click();
  await expect.poll(() => retryBodies.length).toBe(1);
  await expectFrozenReversal(second, 'Incorrect delivery');
  expect(retryBodies).toEqual([original.pending?.payload]);
  expect(posts).toHaveLength(1);
  expect(await storedSupplierReturnIntent(page, uppercaseReversal)).toEqual(original.pending);

  await second.route('**/api/financial-operations/**', (route) =>
    json(route, {
      operationType: 'purchase-receipt-reversal',
      operationKey: key(),
      targetId: REVIEW_RECEIPT_A,
      response: reversalOutcome(REVIEW_RECEIPT_A),
    }),
  );
  await second.getByRole('button', { name: 'Check / retry saved operation' }).click();
  await expect(second.getByText('Saved successfully')).toBeVisible();
  let duplicateLookups = 0;
  await page.route('**/api/financial-operations/**', (route) => {
    duplicateLookups++;
    return route.abort();
  });
  const recover = page.getByRole('button', { name: 'Check / retry saved operation' });
  await recover.click();
  await expect(recover).toHaveCount(0);
  expect(duplicateLookups).toBe(0);
  expect(posts).toHaveLength(1);
  expect(await storedSupplierReturnIntent(page, uppercaseReversal)).toBeNull();
}

export async function checkConcurrentSubmissions(page: Page, server: { origin: string }, context: BrowserContext) {
  const second = await context.newPage();
  const attempts: Array<{ operationKey: string; reason: string }> = [];
  const tabs = [page, second];
  await Promise.all(
    tabs.map(async (tab, index) => {
      await setup(tab);
      await routeReviewReceipt(tab, (route) => {
        attempts.push(route.request().postDataJSON());
        return route.abort('connectionfailed');
      });
      const id = index === 0 ? REVIEW_RECEIPT_A : REVIEW_RECEIPT_A.toUpperCase();
      await tab.goto(`${server.origin}/purchase-receipts/${id}`);
      await chooseReversal(tab);
      await tab.getByRole('textbox', { name: 'Reason', exact: true }).fill('Delivery tab ' + index);
      await expect(
        tab.getByRole('button', { name: 'Confirm full receipt reversal' }),
      ).toBeEnabled();
    }),
  );
  await Promise.all(
    tabs.map((tab) =>
      tab.locator('form').evaluate((form: HTMLFormElement) => form.requestSubmit()),
    ),
  );
  const recover = 'Check / retry saved operation';
  await Promise.all(
    tabs.map((tab) => expect(tab.getByRole('button', { name: recover })).toBeEnabled()),
  );
  expect(attempts).toHaveLength(1);
  await Promise.all(tabs.map((tab) => expectFrozenReversal(tab, attempts[0].reason)));
  expect((await storedSupplierReturnIntent(page, canonicalReversal))?.payload).toEqual(attempts[0]);
  expect(await storedSupplierReturnDraft(page, uppercaseReversal)).toBeNull();
}

export async function checkUppercaseRecovery(page: Page, server: { origin: string }, matches: boolean) {
  const uppercase = REVIEW_RECEIPT_A.toUpperCase();
  const { recover, posts, key } = await openUncertainReversal(page, server.origin, uppercase);
  let reads = 0;
  await page.route('**/api/financial-operations/**', (route) => {
    reads++;
    const targetId = matches ? REVIEW_RECEIPT_A : REVIEW_RECEIPT_B;
    return json(route, {
      operationType: 'purchase-receipt-reversal',
      operationKey: key(),
      targetId,
      response: reversalOutcome(targetId),
    });
  });
  const lookedUp = page.waitForResponse('**/api/financial-operations/**');
  await recover.click();
  expect((await lookedUp).status()).toBe(200);
  if (matches) await expect(page.getByText('Saved successfully')).toBeVisible();
  else {
    await expect(recover).toBeEnabled();
    await expect(
      page.getByRole('alert').filter({ hasText: /outcome is uncertain/i }),
    ).toBeVisible();
  }
  expect(reads).toBe(1);
  expect(posts).toHaveLength(1);
  const stored = await storedSupplierReturnIntent(page, canonicalReversal);
  if (matches) expect(stored).toBeNull();
  else expect(stored?.operationKey).toBe(key());
}

export async function checkRecoveryEnvelope(page: Page, server: { origin: string }) {
  const { recover, posts, key } = await openUncertainReversal(page, server.origin, REVIEW_RECEIPT_A);
  const responses = [{}, reversalOutcome(REVIEW_RECEIPT_B), reversalOutcome(REVIEW_RECEIPT_A)];
  let reads = 0;
  await page.route('**/api/financial-operations/**', (route) =>
    json(route, {
      operationType: 'purchase-receipt-reversal',
      operationKey: key(),
      targetId: REVIEW_RECEIPT_A,
      response: responses[reads++],
    }),
  );
  for (let index = 0; index < 2; index++) {
    const lookedUp = page.waitForResponse('**/api/financial-operations/**');
    await recover.click();
    expect((await lookedUp).status()).toBe(200);
    await expect(recover).toBeEnabled();
    await expect(
      page.getByRole('alert').filter({ hasText: /outcome is uncertain/i }),
    ).toBeVisible();
    expect(
      (await storedSupplierReturnIntent(page, 'reversal:' + REVIEW_RECEIPT_A))?.operationKey,
    ).toBe(key());
    expect(posts).toHaveLength(1);
  }
  await recover.click();
  await expect(page.getByText('Saved successfully')).toBeVisible();
  expect(await storedSupplierReturnIntent(page, 'reversal:' + REVIEW_RECEIPT_A)).toBeNull();
  expect(reads).toBe(3);
  expect(posts).toHaveLength(1);
}
