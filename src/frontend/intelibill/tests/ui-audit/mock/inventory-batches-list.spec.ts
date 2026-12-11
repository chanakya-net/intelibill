import { expect, test } from '@playwright/test';
import { APPROVED_PALETTES } from '../fixtures/palette-audit.helper';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures } from '../support/audit-page';
import { batchPage, isBatchPageUrl } from '../fixtures/batch-directory.fixture';
import {
  openBatches,
  DENSE_BATCHES,
  LONG_BATCH,
  verifyMetricRows,
  filterBatchRequestFailures,
  BATCHES,
  selectBatchStatus,
  selectBatchDate,
  assertDesktopHorizontalScroll,
  assertDesktopCellsBounded,
  assertBounds,
  assertCardContentsBounded,
  assertEditBatchDialogPalette,
  assertCountStockDialogPalette,
} from './inventory-batches.helpers';

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('inventory-batches-list', () => {
  test('opens the last visible batch action menu above the table scroll boundary', async ({ page }) => {
    await openBatches(page, 'ready', DENSE_BATCHES);
    const viewport = page.locator('app-batches-table .ib-table-viewport:visible');
    const trigger = viewport.getByRole('button', { name: 'Actions' }).last();
    await trigger.click();

    const menu = page.getByRole('menu');
    await expect(menu.getByRole('menuitem', { name: 'Print labels' })).toBeInViewport({ ratio: 0.95 });
    await expect(viewport.getByRole('menu')).toHaveCount(0);
    await page.keyboard.press('Escape');
    await expect(menu).toBeHidden();
    await expect(trigger).toBeFocused();
  });

  test('requests pages and searches batches beyond the first page', async ({ page }, testInfo) => {
    const mobile = testInfo.project.name === 'chromium-mobile';
    const rows = page.locator(mobile ? '.batch-card-item' : '.desktop-table tbody tr');
    await openBatches(page, 'ready', DENSE_BATCHES);
    await expect(rows).toHaveCount(10);
    await expect(rows.filter({ hasText: 'Dense batch item 12' })).toHaveCount(0);

    const secondPage = page.waitForResponse(response => {
      const url = new URL(response.url());
      return isBatchPageUrl(url) && url.searchParams.get('pageNumber') === '2';
    });
    await page.locator('.ib-pagination__controls button').last().click();
    expect((await (await secondPage).json()).items).toHaveLength(2);
    await expect(rows).toHaveCount(2);

    const searchResult = page.waitForResponse(response => {
      const url = new URL(response.url());
      return isBatchPageUrl(url) && url.searchParams.get('search') === 'item 12';
    });
    await page.locator('input[name="batchFilterSearch"]').fill('item 12');
    const result = await searchResult;
    expect(new URL(result.url()).searchParams.get('pageNumber')).toBe('1');
    await expect(rows).toHaveCount(1);
    await expect(rows).toContainText('Dense batch item 12');
  });

  test('keeps batch stock and adjustment details aligned in the dialog viewport', async ({ page }, testInfo) => {
    const batch = { ...LONG_BATCH, quantity: 10.125, quantityScale: 3, quarantinedQuantity: 3, availableQuantity: 7.125 };
    await openBatches(page, 'ready', [batch]);
    const row = page.locator('.desktop-table tbody tr:visible, .batch-card-item:visible').first();
    await row.getByRole('button', { name: 'Actions' }).click();
    await page.getByRole('menuitem', { name: 'Adjust batch' }).click();

    const dialog = page.getByRole('dialog');
    await expect(dialog.locator('.ib-modal__subtitle')).toHaveText(batch.itemName + ' · ' + batch.batchNumber);
    await expect(dialog.locator('.ib-kpi__value')).toHaveText(['10.125', '9.125', '₹ 90.00', '₹ -90.00']);
    await dialog.getByLabel('Quantity', { exact: true }).fill('0.125');
    await expect(dialog.locator('.ib-kpi__value').nth(1)).toHaveText('10');
    const mobile = testInfo.project.name === 'chromium-mobile';
    await verifyMetricRows(page, mobile ? 2 : 4);
    await dialog.getByRole('button', { name: 'Cancel' }).click();

    await page.route('**/api/expiry-policies/items/*', (route) => route.fulfill({ json: { catalogVersion: 1 } }));
    const root = {
      id: 'original-hold', rootChangeId: null, action: 'Quarantine', quantity: 3, sourceKind: 'SaleReturn',
      reasonCode: 'Expiry.Expired', businessDate: '2026-07-29', sourceId: 'return-1', actorUserId: 'owner',
    };
    await page.route('**/api/inventory/batches/*/dispositions', (route) => route.fulfill({ json: [root] }));
    const batchDetails = page.waitForResponse(response => {
      const url = new URL(response.url());
      return isBatchPageUrl(url) && url.searchParams.get('batchId') === batch.id;
    });
    await row.getByRole('button', { name: 'Quarantine and history' }).click();
    expect(new URL((await batchDetails).url()).searchParams.get('pageSize')).toBe('1');
    await expect(dialog.locator('.stock-summary strong')).toHaveText(['10.125', '3', '7.125']);
    await verifyMetricRows(page, 3);
    await expect(dialog.getByLabel('Original quarantine event')).toBeVisible();
    const history = dialog.getByRole('region', { name: 'Quarantine and history' });
    await expect(history.getByRole('listitem')).toContainText('Customer return');
    const stockBounds = await dialog.locator('.stock-summary').boundingBox();
    const historyBounds = await history.boundingBox();
    expect(historyBounds?.width).toBe(stockBounds?.width);
    expect(historyBounds?.y).toBeGreaterThan((stockBounds?.y ?? 0) + (stockBounds?.height ?? 0));
    await history.getByText('Audit details').click();
    await expect(history.getByText(/return-1/)).toBeVisible();

    await page.route('**/api/inventory/batches/*/dispositions', (route) => route.fulfill({ json: [] }));
    await page.route(isBatchPageUrl, (route) => route.fulfill({
      json: batchPage([{ ...batch, quarantinedQuantity: 0, availableQuantity: batch.quantity }]),
    }));
    await dialog.getByRole('button', { name: 'Refresh details' }).click();
    await expect(dialog.getByText('No active quarantine holds for this batch.')).toBeVisible();
    await expect(dialog.locator('.stock-summary strong')).toHaveText(['10.125', '0', '10.125']);
    await dialog.locator('footer').getByRole('button', { name: 'Close' }).click();
    await expect(dialog).toBeHidden();
  });

  test('keeps blocked receipt cost correction dialog body within width for long batches', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await openBatches(page, 'ready', [LONG_BATCH]);
      const row = page.locator('.desktop-table tbody tr:visible, .batch-card-item:visible').first();
      await row.getByRole('button', { name: 'Actions' }).click();
      await page.getByRole('menuitem', { name: 'Correct receipt cost', exact: true }).click();

      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      await expect(dialog.getByTestId('receipt-cost-unresolved')).toBeVisible();
      const bodyFits = await dialog
        .locator('.ib-modal__body')
        .evaluate((element) => element.scrollWidth <= element.clientWidth);
      expect(bodyFits).toBe(true);

      await dialog.getByRole('button', { name: 'Cancel' }).click();
      await expect(dialog).toBeHidden();
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps loading separate from an API error state', async ({ page }) => {
    const loadingCollector = collectBrowserFailures(page);
    try {
      await openBatches(page, 'loading');
      await expect(page.locator('app-page-skeleton')).toBeVisible();
      await expect(page.locator('.ib-empty')).toBeHidden();
      await expect(page.locator('.desktop-table')).toBeHidden();
      assertNoUnexpectedBrowserFailures(loadingCollector.failures);
    } finally {
      loadingCollector.dispose();
    }

    const errorCollector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('503') && message.includes('Failed to load'),
      ignoreResponse: (response) => isBatchPageUrl(new URL(response.url())) && response.status() === 503,
    });
    try {
      await openBatches(page, 'error');
      await expect(page.locator('ib-error-banner')).toBeVisible();
      await expect(page.locator('ib-error-banner')).toContainText(
        'Failed to load inventory batches',
      );
      await expect(page.locator('.ib-empty')).toBeHidden();
      await expect(page.locator('.desktop-table')).toBeHidden();
      assertNoUnexpectedBrowserFailures(filterBatchRequestFailures(errorCollector.failures));
    } finally {
      errorCollector.dispose();
    }
  });

  test('renders a successful empty response without loading or error UI', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page);
    try {
      await openBatches(page, 'ready', []);
      const isMobile = testInfo.project.name === 'chromium-mobile';
      const emptyState = page.locator('.ib-empty:visible');

      await expect(emptyState).toBeVisible();
      await expect(emptyState).toContainText('No products added yet');
      await expect(
        page.locator(
          isMobile ? '.batch-card-item' : '.desktop-table tbody tr:has(td:not([colspan]))',
        ),
      ).toHaveCount(0);
      await expect(page.locator('app-page-skeleton, ib-error-banner')).toBeHidden();
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('filters populated data, exposes no-results, and opens row actions', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page);
    try {
      await openBatches(page, 'ready', BATCHES);
      const isMobile = testInfo.project.name === 'chromium-mobile';
      const rows = page.locator(isMobile ? '.batch-card-item' : '.desktop-table tbody tr');
      await expect(rows).toHaveCount(BATCHES.length);

      const search = page.locator('input[name="batchFilterSearch"]');
      await search.fill('voided');
      await expect(rows).toHaveCount(1);
      await expect(rows).toContainText('Voided inventory batch');

      await search.fill('does-not-exist');
      await expect(page.locator('.ib-empty:visible')).toBeVisible();
      await search.fill('');

      await selectBatchStatus(page, 'Voided');
      await expect(rows).toHaveCount(1);
      await expect(rows).toContainText('Voided inventory batch');

      await selectBatchStatus(page, 'All');
      await selectBatchDate(page, 'batch-from-date', '2026-07-28');
      await expect(rows).toHaveCount(2);
      await selectBatchDate(page, 'batch-to-date', '2026-07-28');
      await expect(rows).toHaveCount(1);
      await expect(rows).toContainText('Voided inventory batch');

      await page.getByRole('button', { name: 'Clear' }).click();
      await expect(search).toHaveValue('');
      await expect(rows).toHaveCount(BATCHES.length);

      const actions = rows.first().getByRole('button', { name: 'Actions' });
      await actions.click();
      const menu = page.locator('.row-menu[role="menu"]:visible');
      await expect(menu).toBeVisible();
      await expect(menu.getByText('Adjust Batch', { exact: true })).toBeVisible();
      await expect(menu).toBeInViewport();
      await menu.getByText('Adjust Batch', { exact: true }).click();
      await expect(page.locator('[role="dialog"] .ib-modal:visible')).toBeVisible();
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('preserves table scrolling, pagination, and bounded cells/cards for dense long values', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await page.setViewportSize({ width: 1024, height: 900 });
      await openBatches(page, 'ready', DENSE_BATCHES);
      await expect(page.locator('.desktop-table')).toBeVisible();
      await expect(page.locator('.mobile-grid-container')).toBeHidden();
      await expect(page.locator('.ib-pagination')).toBeVisible();
      await expect(page.locator('.ib-table-wrap')).toHaveCount(1);
      await assertDesktopHorizontalScroll(page);
      await assertDesktopCellsBounded(page);
      await page.locator('.ib-pagination__controls button').last().click();
      await expect(page.locator('.desktop-table tbody')).toContainText('Dense batch item 11');

      await page.setViewportSize({ width: 375, height: 667 });
      await page.reload();
      await expect(page.locator('.mobile-grid-container')).toBeVisible();
      await expect(page.locator('.desktop-table')).toBeHidden();
      await expect(page.locator('.batch-card-item')).toHaveCount(10);
      const longCard = page.locator('.batch-card-item').filter({ hasText: LONG_BATCH.itemName });
      await expect(longCard).toHaveCount(1);
      await assertBounds(page, '.batches-filter-bar, ib-page-header');
      await assertCardContentsBounded(longCard);

      const actions = longCard.getByRole('button', {
        name: 'Actions',
      });
      await actions.click();
      await expect(page.locator('.row-menu[role="menu"]:visible')).toContainText('Print labels');
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('renders translated batches text in Hindi', async ({ page }) => {
    const collector = collectBrowserFailures(page);
    try {
      await openBatches(page, 'ready', BATCHES, 'hi-IN');
      await expect(page.locator('.batches-page h1')).toHaveText('इन्वेंटरी बैचेस');
      await expect(page.locator('#batch-status.ib-seg-filter')).toHaveAttribute(
        'aria-label',
        'स्थिति',
      );
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  for (const [spec, mode] of [
    [APPROVED_PALETTES[1], 'dark'],
    [APPROVED_PALETTES[3], 'light'],
  ] as const) {
    test(`themes batch editor muted roles, count dialog states, and row menu @palette-state ${spec.id} ${mode}`, async ({
      page,
    }, testInfo) => {
      const collector = collectBrowserFailures(page);
      const isMobile = testInfo.project.name === 'chromium-mobile';
      try {
        await openBatches(page, 'ready', BATCHES, 'en-IN', mode, spec.id);
        await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
        await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);

        await assertEditBatchDialogPalette(page, spec, mode, isMobile);
        await assertCountStockDialogPalette(page, spec, mode, isMobile);
        assertNoUnexpectedBrowserFailures(collector.failures);
      } finally {
        collector.dispose();
      }
    });
  }
});
