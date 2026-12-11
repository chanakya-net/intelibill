import { requiredValue } from '../../helpers/required-value';
import { CANCELLATION_SALE, CANCELLED_SALE } from '../fixtures/sale-invoices.fixture';
import { expect, test, type Route } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures } from '../support/audit-page';
import {
  installLongLedger,
  visitSales,
  installSalesScenario,
  LONG_SALES,
  waitForSalesResponse,
  FILTERED_SALES,
  SEARCH_SALES,
  PAGE_TWO_SALES,
  assertSalesControlsFit,
  assertNoPageOverflow,
  openSales,
} from './sales-history.fixture';

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('sales-history', () => {
  test('uses the available desktop height for sales rows', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'wide desktop layout');
    await page.setViewportSize({ width: 1480, height: 900 });
    await installLongLedger(page);
    await visitSales(page);

    const viewport = page.locator('.ledger-panel .ib-table-viewport');
    await expect(viewport.locator('tbody tr')).toHaveCount(20);
    const fullyVisibleRows = await viewport.evaluate((element) => {
      const visibleBottom = element.getBoundingClientRect().top + element.clientHeight;
      return Array.from(element.querySelectorAll('tbody tr'))
        .filter((row) => row.getBoundingClientRect().bottom <= visibleBottom).length;
    });
    expect(fullyVisibleRows).toBeGreaterThanOrEqual(5);

    const pager = page.locator('.pagination-bar');
    await expect(pager).toBeInViewport({ ratio: 1 });
    await expect(pager.locator('.cancellation-summary')).toBeVisible();
    const pagerTop = requiredValue((await pager.boundingBox())).y;
    await viewport.hover();
    await page.mouse.wheel(0, 260);
    await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
    expect(requiredValue((await pager.boundingBox())).y).toBeCloseTo(pagerTop, 0);
  });

  test('keeps rows and pagination reachable below tall ledger controls', async ({ page }, testInfo) => {
    if (testInfo.project.name === 'chromium-desktop') {
      await page.setViewportSize({ width: 1280, height: 720 });
    }
    await installLongLedger(page);
    await visitSales(page);

    const viewport = page.locator('.ledger-panel .ib-table-viewport');
    await expect(viewport.locator('tbody tr')).toHaveCount(20);
    await viewport.hover({ position: { x: 45, y: 54 } });
    await page.mouse.wheel(0, 260);
    await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
    await page.locator('.pager > .pager-btn').last().click();
    await expect(viewport.locator('tbody')).toContainText('INV-PAGE-TWO-ONLY');
  });

  test('filters, clears, paginates, and opens a dense sales row', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    const salesRequests: string[] = [];
    try {
      await installSalesScenario(page, 'ready', [], salesRequests);
      await visitSales(page);

      await expect(page.locator('tbody')).toContainText(LONG_SALES[0].invoiceNumber);
      await expect(page.locator('tbody')).toContainText('Partially paid');
      await expect(page.locator('tbody')).toContainText('UPI');
      await expect(page.locator('tbody')).toContainText('Credit');
      await expect(page.locator('.status-filter')).toContainText('Partially paid');
      await expect(page.locator('.page-status')).toContainText('Page 1 of 3');

      const statusResponse = waitForSalesResponse(page, { status: 'paid', page: '1' });
      await page.locator('.status-filter').getByRole('button', { name: 'Paid', exact: true }).click();
      await statusResponse;
      await expect(page.locator('tbody')).toContainText(FILTERED_SALES[0].invoiceNumber);

      const searchResponse = waitForSalesResponse(page, {
        status: 'paid',
        search: 'Alexandria',
        page: '1',
      });
      await page.locator('.search-field input').fill('Alexandria');
      await searchResponse;
      await expect(page.locator('tbody')).toContainText(SEARCH_SALES[0].invoiceNumber);

      const clearResponse = waitForSalesResponse(page, { page: '1', status: null, search: null });
      await page.locator('.clear-filters-btn').click();
      await clearResponse;
      await expect(page.locator('.search-field input')).toHaveValue('');
      await expect(page.locator('tbody')).toContainText(LONG_SALES[0].invoiceNumber);

      const requestCountBeforePageTwo = salesRequests.length;
      const pageTwoResponse = page.waitForResponse((response) => {
        const url = new URL(response.url());
        return url.pathname === '/api/sales' && url.searchParams.get('page') === '2';
      });
      await page.getByRole('button', { name: /next page/i }).click();
      await pageTwoResponse;
      await expect(page.locator('.page-status')).toContainText('Page 2 of 3');
      await expect(page.locator('.showing')).toContainText(/21.*40.*60/);
      await expect(page.locator('tbody')).toContainText(PAGE_TWO_SALES[0].invoiceNumber);
      expect(salesRequests.slice(requestCountBeforePageTwo)).toHaveLength(1);

      const saleDetailResponse = page.waitForResponse(
        (response) => new URL(response.url()).pathname === '/api/sales/sale-paid',
      );
      await page
        .getByRole('button', { name: /view receipt/i })
        .first()
        .click();
      await saleDetailResponse;
      await expect(page.locator('[role="dialog"] .ib-modal')).toBeVisible();

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps sales controls and dense data usable in every locale and audit viewport', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual locale and viewport matrix');
    test.setTimeout(120_000);
    const collector = collectBrowserFailures(page);
    try {
      for (const locale of SUPPORTED_LANGUAGES) {
        for (const viewport of [
          { width: 1440, height: 900 },
          { width: 360, height: 800 },
        ]) {
          await installSalesScenario(page, 'ready', [], [], locale);
          await page.setViewportSize(viewport);
          await visitSales(page);
          await expect(page.locator('tbody')).toContainText(requiredValue(LONG_SALES[0].customerName));
          await expect(page.locator('.table-wrap')).toHaveCSS('overflow-x', 'auto');
          const tableDimensions = await page.locator('.table-wrap').evaluate((element) => ({
            clientWidth: element.clientWidth,
            scrollWidth: element.scrollWidth,
          }));
          expect(tableDimensions.scrollWidth).toBeGreaterThanOrEqual(tableDimensions.clientWidth);
          await assertSalesControlsFit(page);
          await expect(page.locator('.sales-ledger-page')).not.toContainText('sales.history.');
          await assertNoPageOverflow(page);
        }
      }
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('presents loading, empty, and error feedback without active list controls', async ({
    page,
  }) => {
    const loadingCollector = collectBrowserFailures(page);
    try {
      await installSalesScenario(page, 'loading');
      await page.goto('/sales');
      await expect(page.locator('.ib-skeleton').first()).toBeVisible();
      await expect(page.locator('.clear-filters-btn')).toBeDisabled();
      await expect(page.locator('.search-field input')).toBeDisabled();
      assertNoUnexpectedBrowserFailures(loadingCollector.failures);
    } finally {
      loadingCollector.dispose();
    }

    const emptyCollector = collectBrowserFailures(page);
    try {
      await openSales(page, 'empty');
      await expect(page.locator('.empty-state')).toBeVisible();
      await expect(page.locator('.empty-state')).toContainText('No sales found');
      assertNoUnexpectedBrowserFailures(emptyCollector.failures);
    } finally {
      emptyCollector.dispose();
    }

    const errorCollector = collectBrowserFailures(page, {
      ignoreConsole: (message) =>
        message.includes('503') && message.includes('Failed to load resource'),
      ignoreResponse: (response) =>
        response.url().includes('/api/sales') && response.status() === 503,
    });
    try {
      await openSales(page, 'error');
      await expect(page.locator('.error[role="alert"]')).toContainText('Unable to load sales.');
      await expect(page.locator('.ledger-panel')).toBeVisible();
      assertNoUnexpectedBrowserFailures(errorCollector.failures);
    } finally {
      errorCollector.dispose();
    }
  });

  test('opens export format choices and triggers the chosen export request', async ({ page }) => {
    const collector = collectBrowserFailures(page);
    const exportRequests: string[] = [];
    try {
      await installSalesScenario(page, 'ready', exportRequests);
      await visitSales(page);

      await page.locator('[data-export-trigger]').click();
      await expect(page.getByRole('menuitem', { name: 'PDF' })).toBeVisible();
      await page.getByRole('menuitem', { name: 'PDF' }).click();
      await expect.poll(() => exportRequests).toHaveLength(1);
      expect(exportRequests[0]).toContain('format=pdf');

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });
});

test('sale cancellation recovers exact frozen intent after reload and prints linked facts', async ({
  page,
// eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
}, testInfo) => {
  await installSalesScenario(page, 'ready');
  let cancelled = false;
  let previewCalls = 0;
  const sent: unknown[] = [];
  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  await page.route('**/api/sales/sale-paid', (route) =>
    json(route, cancelled ? CANCELLED_SALE : CANCELLATION_SALE),
  );
  await page.route('**/api/sales/sale-paid/cancellation-preview', (route) => {
    previewCalls++;
    return json(route, {
      saleId: 'sale-paid',
      invoiceNumber: CANCELLATION_SALE.invoiceNumber,
      document: CANCELLATION_SALE.document,
      status: 'Posted',
      expectedVersion: 7,
      eligible: true,
      postingEnabled: true,
      businessDate: '2026-11-08',
      reasons: [],
      lines: [
        {
          saleItemId: 'sale-line',
          itemId: 'item-1',
          inventoryBatchId: 'batch-1',
          quantity: 2,
          description: 'Frozen item',
          uqc: 'NOS',
        },
      ],
      totalAmount: 200,
      dueReductionAmount: 120,
      cashRefundAmount: 80,
      externalRefundAmount: 0,
      creditRestorationAmount: 0,
      requiresGoodsConfirmation: true,
      requiresCashRefundConfirmation: true,
    });
  });
  await page.route('**/api/sales/sale-paid/cancellations', (route) => {
    sent.push(route.request().postDataJSON());
    if (sent.length === 1) return route.abort('failed');
    cancelled = true;
    return json(route, CANCELLED_SALE.cancellation);
  });
  await page.route('**/api/financial-operations/sale-cancellation/**', (route) =>
    json(route, { code: 'Operation.NotFound' }, 404),
  );
  await visitSales(page);
  if (testInfo.project.name === 'chromium-mobile') {
    for (const button of await page.locator('.status-filter button').all()) {
      expect(await button.evaluate(x => x.scrollWidth <= x.clientWidth + 1)).toBe(true);
    }
  }
  await page
    .getByRole('button', { name: /view receipt/i })
    .first()
    .click();
  await page.getByRole('button', { name: /Cancel sale/ }).click();
  const dialog = page.getByTestId('sale-cancellation-dialog');
  await expect(dialog).toContainText('Frozen item');
  await expect(dialog).toContainText('120.00');
  await expect(dialog).toContainText('80.00');
  const submit = dialog.getByRole('button', { name: 'Confirm cancellation' });
  await expect(submit).toBeDisabled();
  await dialog.locator('textarea').fill('Duplicate online receipt');
  await dialog.locator('input[type=checkbox]').nth(0).check();
  await expect(submit).toBeDisabled();
  await dialog.locator('input[type=checkbox]').nth(1).check();
  await expect(submit).toBeEnabled();
  await page.screenshot({ path: testInfo.outputPath('cancellation-dialog.png'), fullPage: true });
  await submit.click();
  await expect(dialog).toContainText('The outcome is unknown.');
  await page.reload();
  await page
    .getByRole('button', { name: /view receipt/i })
    .first()
    .click();
  await page.getByRole('button', { name: /Cancel sale/ }).click();
  await expect(dialog).toContainText('Duplicate online receipt');
  expect(previewCalls).toBe(1);
  await dialog.getByRole('button', { name: 'Check status', exact: true }).click();
  await expect(dialog).toContainText('The outcome is unknown.');
  await expect(dialog.locator('textarea')).toHaveCount(0);
  await page.screenshot({path:testInfo.outputPath('cancellation-recovery.png'),fullPage:true});
  await dialog.getByRole('button', { name: 'Retry same operation', exact: true }).click();
  await expect(page.locator('.sale-cancellation-record')).toContainText('SC-frozen');
  expect(sent).toHaveLength(2);
  expect(sent[1]).toEqual(sent[0]);
  await expect(page.getByRole('button', { name: /Cancel sale/ })).toHaveCount(0);
  await expect(page.getByRole('button', { name: /Return items/ })).toHaveCount(0);
  for (const template of ['a4', 'thermal']) {
    await page.goto('/sales/sale-paid/print?template=' + template);
    const reference = page.locator('.sale-cancellation-record');
    await expect(reference).toContainText('SC-frozen');
    await expect(reference).toContainText(
      "Commercial cancellation record — not a GST credit note. Cash refund is recorded from the operator's confirmation.",
    );
    await expect(reference).toContainText('Frozen seller');
    await page.emulateMedia({ media: 'print' });
    if (template === 'thermal') {
      const a = await reference.boundingBox();
      const b = await page.locator('.thermal-invoice').boundingBox();
      expect(requiredValue(a).width).toBeLessThanOrEqual(requiredValue(b).width);
    }
    await page.screenshot({
      path: testInfo.outputPath('cancellation-' + template + '.png'),
      fullPage: true,
    });
    await page.emulateMedia({ media: 'screen' });
  }
});
