import { writeEvidence } from './evidence';
import { requiredValue } from '../../helpers/required-value';
import { expect, test } from '@playwright/test';
import { resolve } from 'node:path';
import { startPurchaseReceivingServer } from './purchase-receiving-server';
import {
  setup,
  returned,
  receipt,
  json,
  RETURN,
  RECEIPT,
  reversalOutcome,
  chooseReversal,
  openUncertainReversal,
  REVIEW_RECEIPT_A,
  storedSupplierReturnIntent,
  storedSupplierReturnDraft,
  REVIEW_RECEIPT_B,
} from './supplier-return.helpers';
import {
  installShipmentRoutes,
  installCreditRoutes,
  checkPendingApprovals,
  checkFrozenCompletion,
  checkLowercaseRecovery,
  checkLegacyPendingDraft,
  checkConcurrentSubmissions,
  checkUppercaseRecovery,
  checkRecoveryEnvelope,
} from './supplier-return-recovery.helpers';

let server: Awaited<ReturnType<typeof startPurchaseReceivingServer>>;

test.beforeEach(async () => {
  server = await startPurchaseReceivingServer(
    resolve(__dirname, '../../../dist/INVENTORY/browser'),
  );
});
test.afterEach(async () => {
  await server.close();
});
test(
  'pending shipment, acceptance, paid supplier credit and immutable print',
  { tag: '@supplier-returns' },
  async ({ page }) => {
    await setup(page);
    await installShipmentRoutes(page);
    await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
    await page.getByRole('spinbutton', { name: /Quantity/ }).fill('3');
    await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Damaged packaging');
    await page
      .getByRole('button', { name: 'Record supplier shipment', exact: true })
      .last()
      .click();
    await expect(page).toHaveURL(new RegExp('/supplier-returns/' + RETURN));
    await expect(page.getByRole('heading', { name: 'Supplier return reference' })).toBeVisible();
    await expect(
      page.getByText('Commercial reference — not a GST credit/debit note'),
    ).toBeVisible();
    await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Supplier agreed');
    await page.getByRole('spinbutton', { name: 'Frozen rice', exact: true }).fill('0.29');
    await expect(
      page.getByRole('button', { name: 'Accept supplier credit', exact: true }),
    ).toBeEnabled();
    await page.getByRole('spinbutton', { name: 'Frozen rice', exact: true }).fill('300');
    await page.getByRole('button', { name: 'Accept supplier credit', exact: true }).click();
    await expect(page.getByText('Credit accepted on:', { exact: false })).toBeVisible();
    await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
    await expect(page.locator('tbody tr').first()).toContainText('700.00');
    await expect(page.locator('tbody tr').first()).toContainText('300.00');
  },
);
test('uncertain reload and lookup404 retry the exact frozen payload', async ({ page }) => {
  await setup(page);
  let first = true;
  const payloads: string[] = [];
  await page.route('**/api/purchase-receipts/**', (r) => json(r, receipt()));
  let lookups = 0;
  await page.route('**/api/financial-operations/**', (r) => {
    lookups++;
    return json(r, { code: 'Operation.NotFound' }, 404);
  });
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
    if (r.request().method() === 'POST') {
      payloads.push(requiredValue(r.request().postData()));
      if (first) {
        first = false;
        return r.abort('connectionfailed');
      }
      return json(r, returned());
    }
    return json(r, returned());
  });
  await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  await page.getByRole('spinbutton', { name: /Quantity/ }).fill('3');
  await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Damaged packaging');
  await page.getByRole('button', { name: 'Record supplier shipment', exact: true }).last().click();
  await expect(page.getByRole('button', { name: 'Check / retry saved operation' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('spinbutton', { name: /Quantity/ })).toBeDisabled();
  await page.getByRole('button', { name: 'Check / retry saved operation' }).click();
  await expect(page).toHaveURL(new RegExp('/supplier-returns/' + RETURN));
  expect(payloads).toHaveLength(2);
  expect(payloads[1]).toBe(payloads[0]);
  expect(lookups).toBe(1);
  writeEvidence('Scoped 404 after reload: one outcome GET and two byte-identical POST bodies.');
});
test('manager sees pending-only controls at narrow width', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await setup(page, 'Manager');
  await page.route('**/api/purchase-receipts/**', (r) => json(r, receipt()));
  await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  await expect(
    page.getByText('Managers may record pending shipments.', { exact: false }),
  ).toBeVisible();
  await expect(page.getByRole('button', { name: 'Reverse receipt lot', exact: true })).toHaveCount(
    0,
  );
  await expect(page.getByRole('combobox', { name: 'Supplier credit agreement' })).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});
test('long unbroken return number wraps inside 360px viewport', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 });
  await setup(page);
  const longReturnNumber = 'SR-2026-00000000000000000000000000000001';
  await page.route('**/api/supplier-returns/**', (r) =>
    json(r, { ...returned(), returnNumber: longReturnNumber }),
  );
  await page.goto(`${server.origin}/supplier-returns/${RETURN}`);
  const title = page.locator('.returns-command-bar__title');
  await expect(title).toHaveText(longReturnNumber);
  const fits = await page.evaluate(() => {
    const heading = document.querySelector('.returns-command-bar__title');
    return (
      document.documentElement.scrollWidth <= window.innerWidth &&
      !!heading &&
      heading.getBoundingClientRect().right <= window.innerWidth
    );
  });
  expect(fits).toBe(true);
});
test('owner grouped reversal sends every lot version', async ({ page }) => {
  await setup(page);
  let reversed = false;
  await page.route('**/api/purchase-receipts/**', (r) => {
    const id = r.request().url().split('/').pop();
    return json(r, { ...receipt(id), availableQuantity: 10, reversalEligibilityReasons: [] });
  });
  await page.route('**/api/purchase-order-receipts/group-one/reversal', (r) => {
    expect(r.request().postDataJSON().lines).toHaveLength(2);
    reversed = true;
    return json(r, {
      lots: [reversalOutcome(RECEIPT).lots[0], reversalOutcome('receipt-two').lots[0]],
    });
  });
  await page.goto(
    `${server.origin}/purchase-receipts/${RECEIPT}?group=group-one&lots=${RECEIPT},receipt-two`,
  );
  await chooseReversal(page, 'Reverse entire receipt group');
  await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Wrong entire delivery');
  await page.getByRole('textbox', { name: 'Reason', exact: true }).press('Tab');
  await page.getByRole('button', { name: 'Confirm full receipt reversal' }).click();
  await expect(page.getByText('Saved successfully')).toBeVisible();
  expect(reversed).toBe(true);
});

test('a second tab confirms and cleans an uncertain operation without resurrection', async ({
  page,
  context,
}) => {
  await setup(page);
  const payloads: string[] = [];
  let first = true;
  await context.route('**/api/purchase-receipts/**', (r) => json(r, receipt()));
  let lookups = 0;
  await context.route('**/api/financial-operations/**', (r) => {
    lookups++;
    return json(r, { code: 'Operation.NotFound' }, 404);
  });
  await context.route('**/api/supplier-returns**', (r) => {
    if (r.request().method() === 'POST') {
      payloads.push(requiredValue(r.request().postData()));
      if (first) {
        first = false;
        return r.abort('connectionfailed');
      }
    }
    return json(r, returned());
  });
  await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  await page.getByRole('spinbutton', { name: /Quantity/ }).fill('3');
  await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Damaged packaging');
  await page.getByRole('button', { name: 'Record supplier shipment', exact: true }).last().click();
  await expect(page.getByRole('button', { name: 'Check / retry saved operation' })).toBeVisible();
  const other = await context.newPage();
  await other.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  await other.getByRole('button', { name: 'Check / retry saved operation' }).click();
  await expect(other).toHaveURL(new RegExp('/supplier-returns/' + RETURN));
  await page.getByRole('button', { name: 'Check / retry saved operation' }).click();
  await expect(page.getByRole('spinbutton', { name: /Quantity/ })).toBeEnabled();
  expect(payloads).toHaveLength(2);
  expect(payloads[1]).toBe(payloads[0]);
  expect(lookups).toBe(1);
  writeEvidence('Cross-tab confirmation: the original tab issued zero further GETs or POSTs.');
});

test('supplier history pages and searches older pending approvals with the same filters', async ({ page }) => {
  await checkPendingApprovals(page, server);
});

test('return references print frozen lot identity and navigate to the actual source', async ({
  page,
}) => {
  await setup(page);
  let sourceReads = 0;
  await page.route('**/api/supplier-returns/**', (route) =>
    json(route, {
      ...returned(),
      lines: returned().lines.map((line) => ({
        ...line,
        sourceReference: null,
        batchNumberSnapshot: 'Frozen lot A',
      })),
    }),
  );
  await page.route('**/api/purchase-receipts/**', (route) => {
    sourceReads++;
    return json(route, { ...receipt(), batchNumber: 'Renamed live lot' });
  });
  await page.goto(`${server.origin}/supplier-returns/${RETURN}`);
  await expect(page.getByText('Frozen lot A', { exact: true })).toBeVisible();
  expect(sourceReads).toBe(0);
  const source = page.getByRole('link', { name: 'Receipt lot and return history', exact: true });
  await expect(source).toHaveAttribute('href', `/purchase-receipts/${RECEIPT}`);
  await source.click();
  await expect(page.locator('tbody tr').first()).toContainText('Renamed live lot');
});

test('historical references without a frozen lot label use the persisted receipt identity', async ({
  page,
}) => {
  await setup(page);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.route('**/api/supplier-returns/**', (route) =>
    json(route, {
      ...returned(),
      lines: returned().lines.map((line) => ({
        ...line,
        sourceReference: null,
        batchNumberSnapshot: null,
        receiptValueId: '10000000-0000-4000-8000-000000000001',
      })),
    }),
  );
  await page.goto(`${server.origin}/supplier-returns/${RETURN}`);
  await expect(page.locator('app-supplier-return-print-view tbody')).toContainText(
    '10000000-0000-4000-8000-000000000001',
  );
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});

test('restricted detail actions follow source eligibility and shop role', async ({
  page,
  context,
}, info) => {
  await setup(page);
  await page.route('**/api/licensing/shops/*/trading-authority', (route) =>
    json(route, { code: 'Licence.TradingRestricted', enforced: true }, 403),
  );
  await page.route('**/api/purchase-receipts/**', (route) => {
    const id = requiredValue(route.request().url().split('/').pop());
    return json(
      route,
      id === RECEIPT
        ? { ...receipt(id), reversalEligibilityReasons: [] }
        : { ...receipt(id), batchNumber: 'Lot B', returnableQuantity: 0 },
    );
  });
  await page.goto(
    `${server.origin}/purchase-receipts/${RECEIPT}?group=group-one&lots=${RECEIPT},receipt-two`,
  );
  await expect(page.getByRole('spinbutton', { name: /Quantity.*≤ 0/ })).toBeDisabled();
  await expect(page.getByRole('spinbutton', { name: /Quantity.*≤ 6/ })).toBeEnabled();
  await chooseReversal(page, 'Reverse entire receipt group');
  await expect(page.getByText(/Lot B: Full reversal unavailable/)).toBeVisible();
  await page.getByRole('textbox', { name: 'Reason', exact: true }).fill('Incorrect delivery');
  await expect(page.getByRole('button', { name: 'Confirm full receipt reversal' })).toBeDisabled();

  await page.screenshot({
    path: info.outputPath('supplier-return-group-refused.png'),
    fullPage: true,
  });
  const manager = await context.newPage();
  await setup(manager, 'Manager');
  await manager.route('**/api/licensing/shops/*/trading-authority', (route) =>
    json(route, { code: 'Licence.TradingRestricted', enforced: true }, 403),
  );
  await manager.route('**/api/supplier-returns/**', (route) => json(route, returned()));
  await manager.goto(`${server.origin}/supplier-returns/${RETURN}`);
  await expect(manager.getByRole('heading', { name: 'Supplier return reference' })).toBeVisible();
  await expect(manager.getByRole('button', { name: 'Accept supplier credit' })).toHaveCount(0);
  await manager.screenshot({ path: info.outputPath('supplier-return-manager.png') });
});

test('frozen completion survives denied lookup and recovers the matching outcome', async ({
  page,
}, info) => {
  await checkFrozenCompletion(page, server, info);
});

test('a lowercase receipt link recovers an operation dropped from the uppercase link', async ({
  page,
}, info) => {
  await checkLowercaseRecovery(page, server, info);
});

test('legacy noncanonical pending reversal beats an editable draft in both tabs', async ({
  page,
  context,
}) => {
  await checkLegacyPendingDraft(page, server, context);
});

test('concurrent uppercase and lowercase submissions claim one reversal in shared IndexedDB', async ({
  page,
  context,
}) => {
  await checkConcurrentSubmissions(page, server, context);
});

test('same-route navigation cancels a delayed recovery retry and preserves its original intent', async ({
  page,
}, info) => {
  const { recover, posts, key } = await openUncertainReversal(page, server.origin, REVIEW_RECEIPT_A);
  const original = await storedSupplierReturnIntent(page, 'reversal:' + REVIEW_RECEIPT_A);
  const lookupStarted = Promise.withResolvers<void>();
  const releaseLookup = Promise.withResolvers<void>();
  await page.route('**/api/financial-operations/**', async (route) => {
    lookupStarted.resolve();
    await releaseLookup.promise;
    await json(route, { code: 'Operation.NotFound' }, 404);
  });
  await recover.click();
  await lookupStarted.promise;
  try {
    await page.evaluate((target) => {
      history.pushState(history.state, '', '/purchase-receipts/' + target);
      dispatchEvent(new PopStateEvent('popstate', { state: history.state }));
    }, REVIEW_RECEIPT_B);
    const delivered = page.waitForResponse('**/api/financial-operations/**');
    releaseLookup.resolve();
    expect((await delivered).status()).toBe(404);
    await expect(page.locator('tbody tr').first()).toContainText('Review lot B');
    await expect(recover).toHaveCount(0);
    expect(posts).toEqual(['/api/purchase-receipts/' + REVIEW_RECEIPT_A + '/reversal']);
    const preserved = await storedSupplierReturnIntent(page, 'reversal:' + REVIEW_RECEIPT_A);
    expect(preserved?.operationKey).toBe(key());
    expect(preserved?.payload).toEqual(original?.payload);
    expect(await storedSupplierReturnIntent(page, 'reversal:' + REVIEW_RECEIPT_B)).toBeNull();
    await page.screenshot({ path: info.outputPath('modify-1-receipt-b-after-lookup.png') });
  } finally {
    releaseLookup.resolve();
  }
});

for (const matches of [true, false]) {
  test(`uppercase receipt link ${matches ? 'confirms the same GUID' : 'keeps a different GUID unresolved'}`, async ({
    page,
  }) => {
    await checkUppercaseRecovery(page, server, matches);
  });
}

test('matching recovery envelope requires a usable result for the frozen source', async ({
  page,
}) => {
  await checkRecoveryEnvelope(page, server);
});

test('release restores the selected shipment lot and initializes pending credit amounts', async ({
  page,
}, info) => {
  page.setDefaultTimeout(5000);
  await setup(page);
  let suspended = false;
  await installCreditRoutes(page, () => suspended);
  await page.goto(
    `${server.origin}/purchase-receipts/${RECEIPT}?group=group-one&lots=${RECEIPT},receipt-two`,
  );
  const first = page.getByRole('checkbox', { name: /Lot A/ });
  const second = page.getByRole('checkbox', { name: /Lot B/ });
  const secondLot = page.locator('.lot-inputs').filter({ has: second });
  const quantity = secondLot.getByRole('spinbutton', { name: /Quantity/ });
  const amount = secondLot.getByRole('spinbutton', { name: 'Proposed credit amount' });
  await expect(first).toBeEnabled();
  await first.uncheck({ timeout: 5000 });
  await quantity.fill('2');
  await quantity.press('Tab');
  await expect(amount).toHaveValue('200');
  await amount.fill('175.50');
  const reason = page.getByRole('textbox', { name: 'Reason', exact: true });
  await reason.fill('Return only the second lot');
  await reason.press('Tab');
  await expect
    .poll(async () => (await storedSupplierReturnDraft(page, 'shipment:group-one'))?.draft.payload)
    .toMatchObject({
      reason: 'Return only the second lot',
      lines: [
        expect.objectContaining({
          receiptValueId: 'receipt-two',
          quantity: 2,
          proposedCreditAmount: 175.5,
        }),
      ],
    });

  const refreshAuthority = async () => {
    const response = page.waitForResponse((res) => res.url().endsWith('/trading-authority'));
    await page.evaluate(() => window.dispatchEvent(new Event('focus')));
    await response;
  };
  const restricted = page.getByTestId('shop-data-restricted');

  suspended = true;
  await page.reload();
  // ProtectedHistoryAccess hides standalone shop-data routes until local authority confirms release.
  await expect(restricted).toHaveText('Security suspension is enforced for this shop.');
  await expect(second).toHaveCount(0);
  suspended = false;
  await refreshAuthority();
  await expect(restricted).toHaveCount(0);
  await expect(second).toBeChecked();
  await expect(first).not.toBeChecked();
  await expect(quantity).toHaveValue('2');
  await expect(amount).toHaveValue(/175\.5/);
  await page.screenshot({ path: info.outputPath('modify-1-restored-second-lot.png') });

  suspended = true;
  await page.goto(`${server.origin}/supplier-returns/${RETURN}`);
  await expect(restricted).toHaveText('Security suspension is enforced for this shop.');
  suspended = false;
  await refreshAuthority();
  await expect(restricted).toHaveCount(0);
  await expect(page.getByRole('spinbutton', { name: 'Frozen rice', exact: true })).toHaveValue(
    '300',
  );
});

test('fresh source-ineligible refusal explains recorded chronology and retains fields', async ({
  page,
}, info) => {
  await setup(page);
  let posts = 0;
  await page.route('**/api/purchase-receipts/**', (route) => json(route, receipt()));
  await page.route('**/api/supplier-returns', (route) => {
    posts++;
    return json(route, { code: 'SupplierReturn.SourceIneligible' }, 409);
  });
  await page.goto(`${server.origin}/purchase-receipts/${RECEIPT}`);
  const quantity = page.getByRole('spinbutton', { name: /Quantity/ });
  const reason = page.getByRole('textbox', { name: 'Reason', exact: true });
  await quantity.fill('3');
  await reason.fill('Chronology correction');
  await page.getByRole('button', { name: 'Record supplier shipment', exact: true }).last().click();
  await expect(
    page.getByRole('alert').filter({ hasText: /recorded receipt or shipment dates/i }),
  ).toBeVisible();
  await expect(quantity).toHaveValue('3');
  await expect(reason).toHaveValue('Chronology correction');
  expect(posts).toBe(1);
  await expect(page.getByRole('button', { name: 'Check / retry saved operation' })).toHaveCount(0);
  await page.screenshot({ path: info.outputPath('modify-1-source-refusal.png') });
});
