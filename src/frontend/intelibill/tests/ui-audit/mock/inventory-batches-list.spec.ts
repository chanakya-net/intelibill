import { expect, test, type Page } from '@playwright/test';

import {
  APPROVED_PALETTES,
  alternatePaletteFor,
  expectAxeColorContrastClean,
  expectCloseRgb,
  expectContrastAtLeast,
  hexToCssRgb,
  parseRgbaChannels,
  readRootTokenRgb,
  sampleElementColors,
  switchPaletteViaSiblingTab,
  type ApprovedPaletteSpec,
} from '../fixtures/palette-audit.helper';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  mockExternalRequests,
  type BrowserFailure,
} from '../support/audit-page';
import { batchPage, isBatchPageUrl } from '../fixtures/batch-directory.fixture';
import { chooseStatusFilter } from './filter.helpers';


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

async function assertEditBatchDialogPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  const rows = page.locator(isMobile ? '.batch-card-item' : '.desktop-table tbody tr');
  await rows.first().getByRole('button', { name: 'Actions' }).click();
  const menu = page.locator('.row-menu[role="menu"]:visible');
  await expect(menu).toBeVisible();
  await expect(menu).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  await menu.getByText('Edit prices & details', { exact: true }).click();

  const dialog = page.locator('[role="dialog"] .ib-modal:visible');
  await expect(dialog).toBeVisible();
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  const mutedToken = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted'));
  for (const [selector, label] of [
    ['.dialog-hint', 'batch editor hint'],
    ['.currency-field__prefix', 'batch currency prefix'],
  ] as const) {
    const target = dialog.locator(selector).first();
    await expect(target).toBeVisible();
    expectCloseRgb(
      (await sampleElementColors(target)).color,
      [mutedToken[0], mutedToken[1], mutedToken[2]],
      `${spec.id} ${mode} ${label}`,
    );
    await expectContrastAtLeast(target, 4.5, `${spec.id} ${mode} ${label}`);
  }
  const summaryLabel = dialog.locator('.dialog-summary__label').first();
  await expect(summaryLabel).toBeVisible();
  await expectContrastAtLeast(summaryLabel, 4.5, `${spec.id} ${mode} batch summary label`);
  await expectAxeColorContrastClean(page, '.cdk-overlay-pane .ib-modal');
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toHaveCount(0);
}

async function assertCountStockDialogPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  const rows = page.locator(isMobile ? '.batch-card-item' : '.desktop-table tbody tr');
  await rows.first().getByRole('button', { name: 'Actions' }).click();
  const menu = page.locator('.row-menu[role="menu"]:visible');
  await expect(menu).toBeVisible();
  await menu.getByText('Count stock', { exact: true }).click();

  const dialog = page.locator('[role="dialog"] .ib-modal:visible');
  await expect(dialog).toBeVisible();
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));

  const countedInput = dialog.locator('#countedQuantity');
  await countedInput.fill('2.1234');
  await expectContrastAtLeast(
    dialog.locator('.dialog-preview span').first(),
    4.5,
    `${spec.id} ${mode} count preview label`,
  );
  const negativeDelta = dialog.locator('.dialog-preview strong.tone-danger');
  await expect(negativeDelta).toBeVisible();
  const dangerFg = parseRgbaChannels(await readRootTokenRgb(page, '--ib-danger-fg'));
  expectCloseRgb(
    (await sampleElementColors(negativeDelta)).color,
    [dangerFg[0], dangerFg[1], dangerFg[2]],
    `${spec.id} ${mode} count negative delta color`,
  );
  await expectContrastAtLeast(negativeDelta, 4.5, `${spec.id} ${mode} count negative delta`);
  const precisionError = dialog.getByTestId('count-quantity-precision');
  await expect(precisionError).toBeVisible();
  await expectContrastAtLeast(precisionError, 4.5, `${spec.id} ${mode} count field error`);
  await expectAxeColorContrastClean(page, '.cdk-overlay-pane .ib-modal');

  const alternate = alternatePaletteFor(spec.id);
  await switchPaletteViaSiblingTab(page, alternate.id);
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(alternate[mode].surface));
}

type BatchState = 'loading' | 'error' | 'ready';

interface MockBatch {
  readonly id: string;
  readonly shopId: string;
  readonly itemId: string;
  readonly itemName: string;
  readonly barcode: string;
  readonly batchNumber: string;
  readonly quantity: number;
  readonly originalQuantity: number;
  readonly costPrice: number;
  readonly mrp: number;
  readonly salesPrice: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly expiryDate: string | null;
  readonly manufacturingDate: string | null;
  readonly supplierId: string | null;
  readonly supplierName: string | null;
  readonly isVoided: boolean;
  readonly createdAt: string;
  readonly updatedAt: string | null;
}

const LONG_BATCH = createBatch('1', {
  itemName:
    'Extraordinarily long inventory item name that must remain inside a compact mobile batch card',
  barcode: 'LONG-BARCODE-1234567890123456789012345678901234567890',
  batchNumber: 'LONG-BATCH-NUMBER-1234567890123456789012345678901234567890',
});
const BATCHES = [
  LONG_BATCH,
  createBatch('2', {
    itemName: 'Voided inventory batch',
    isVoided: true,
    createdAt: '2026-07-28T00:00:00.000Z',
  }),
  createBatch('3', { itemName: 'Active stock batch', createdAt: '2026-07-27T00:00:00.000Z' }),
];
const DENSE_BATCHES = Array.from({ length: 12 }, (_, index) =>
  index === 0
    ? LONG_BATCH
    : createBatch(String(index + 1), { itemName: `Dense batch item ${index + 1}` }),
);

async function openBatches(
  page: Page,
  state: BatchState,
  batches: readonly MockBatch[] = [],
  locale = 'en-IN',
  theme?: 'light' | 'dark',
  palette?: ApprovedPaletteSpec['id'],
): Promise<void> {
  const localStorageEntries: Record<string, string> = {
    ...(theme ? { 'intelibill.theme.v1': theme } : {}),
    ...(palette ? { 'intelibill.merchant.palette.v1': palette } : {}),
  };
  await mockExternalRequests(page, { authenticated: true, locale, localStorageEntries });
  await page.route('http://localhost:5277/api/suppliers', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
  });
  await page.route(isBatchPageUrl, async (route) => {
    if (state === 'loading') {
      await new Promise<void>(() => undefined);
      return;
    }

    if (state === 'ready') {
      const params = new URL(route.request().url()).searchParams;
      await route.fulfill({ json: filterBatchPage(batches, params) });
      return;
    }

    await route.fulfill({
      status: 503,
      contentType: 'application/json',
      body: JSON.stringify({ title: 'Inventory.LoadFailed' }),
    });
  });
  await page.goto('/inventory/batches');
  await expect(page.locator('.batches-page')).toBeVisible();
}

function filterBatchPage(batches: readonly MockBatch[], params: URLSearchParams) {
  const search = params.get('search')?.toLowerCase() ?? '';
  const status = params.get('status');
  const batchId = params.get('batchId');
  const from = params.get('from') ?? '';
  const to = params.get('to') ?? '';
  const items = batches.filter(batch => {
    const matchesSearch = [batch.itemName, batch.barcode, batch.batchNumber].some(value => value.toLowerCase().includes(search));
    const matchesStatus = !status || status === 'all' || batch.isVoided === (status === 'voided');
    return (!batchId || batch.id === batchId)
      && matchesSearch
      && matchesStatus
      && (!from || batch.createdAt >= from)
      && (!to || batch.createdAt < to);
  });
  return batchPage(items, Number(params.get('pageNumber')), Number(params.get('pageSize')));
}

function createBatch(id: string, patch: Partial<MockBatch> = {}): MockBatch {
  return {
    id: `batch-${id}`,
    shopId: 'ui-audit-shop',
    itemId: `item-${id}`,
    itemName: `Batch item ${id}`,
    barcode: `BARCODE-${id}`,
    batchNumber: `BATCH-${id}`,
    quantity: 10,
    originalQuantity: 10,
    costPrice: 90,
    mrp: 120,
    salesPrice: 110,
    taxRatePercent: 5,
    taxIncluded: false,
    expiryDate: null,
    manufacturingDate: null,
    supplierId: null,
    supplierName: null,
    isVoided: false,
    createdAt: '2026-07-29T00:00:00.000Z',
    updatedAt: null,
    ...patch,
  };
}

async function assertBounds(page: Page, selector: string): Promise<void> {
  const outsideViewport = await page.locator(selector).evaluateAll((elements) =>
    elements.some((element) => {
      const box = element.getBoundingClientRect();
      return box.left < 0 || box.right > innerWidth;
    }),
  );

  expect(outsideViewport).toBe(false);
}

async function assertDesktopHorizontalScroll(page: Page): Promise<void> {
  const tableContainer = page.locator('.ib-table-wrap');
  const styles = await tableContainer.evaluate((element) => getComputedStyle(element).overflowX);

  expect(styles).toMatch(/auto|scroll/);
  await expect
    .poll(() => tableContainer.evaluate((element) => element.scrollWidth > element.clientWidth))
    .toBe(true);
}

async function assertDesktopCellsBounded(page: Page): Promise<void> {
  const longValues = [LONG_BATCH.itemName, LONG_BATCH.barcode, LONG_BATCH.batchNumber];
  const geometry = await page
    .locator('.ib-table-wrap')
    .evaluate(measureDesktopCells, longValues);

  expect(geometry.cellCount).toBeGreaterThan(0);
  expect(geometry.longCellCount).toBe(longValues.length);
  expect(geometry.escaped).toEqual([]);
  expect(geometry.overlapped).toEqual([]);
}

function measureDesktopCells(container: HTMLElement, values: readonly string[]) {
  const table = container.querySelector<HTMLTableElement>('table');
  if (!table) return { cellCount: 0, longCellCount: 0, escaped: [], overlapped: [] };

  const tableBounds = table.getBoundingClientRect();
  const cells = Array.from(table.querySelectorAll<HTMLElement>('thead th, tbody td')).filter(
    (cell) => cell.getBoundingClientRect().width > 0,
  );
  const escaped = cells.filter((cell) => {
    const bounds = cell.getBoundingClientRect();
    return (
      bounds.left < tableBounds.left - 1 ||
      bounds.right > tableBounds.right + 1 ||
      cell.scrollWidth > cell.clientWidth + 1 ||
      cell.scrollHeight > cell.clientHeight + 1
    );
  });
  const longCells = cells.filter((cell) =>
    values.some((value) => cell.textContent?.includes(value)),
  );
  const overlapped = longCells.filter((cell) => {
    const bounds = cell.getBoundingClientRect();
    return Array.from(cell.parentElement?.children ?? []).some((sibling) => {
      if (sibling === cell) return false;
      const siblingBounds = sibling.getBoundingClientRect();
      return bounds.left < siblingBounds.right - 1 && bounds.right > siblingBounds.left + 1;
    });
  });

  return {
    cellCount: cells.length,
    longCellCount: longCells.length,
    escaped: escaped.map((cell) => cell.textContent?.trim().slice(0, 80)),
    overlapped: overlapped.map((cell) => cell.textContent?.trim().slice(0, 80)),
  };
}

async function assertCardContentsBounded(card: ReturnType<Page['locator']>): Promise<void> {
  const geometry = await card.evaluate((element) => {
    const cardBounds = element.getBoundingClientRect();
    const details = element.querySelector<HTMLElement>('.batch-card-details');
    const children = Array.from(element.querySelectorAll<HTMLElement>('.batch-card-content > *'));

    return {
      cardHeight: cardBounds.height,
      detailsWidth: details?.getBoundingClientRect().width ?? 0,
      hasOverflowingChild: children.some((child) => {
        const bounds = child.getBoundingClientRect();
        return bounds.left < cardBounds.left - 2 || bounds.right > cardBounds.right + 2;
      }),
    };
  });

  expect(geometry.detailsWidth).toBeGreaterThanOrEqual(160);
  expect(geometry.cardHeight).toBeLessThan(500);
  expect(geometry.hasOverflowingChild).toBe(false);
}

async function selectBatchStatus(page: Page, label: string): Promise<void> {
  await chooseStatusFilter(page, 'batch-status', label);
}

async function selectBatchDate(page: Page, inputId: string, isoDate: string): Promise<void> {
  await page.locator(`input#${inputId}`).fill(isoDate);
}

function filterBatchRequestFailures(failures: readonly BrowserFailure[]): BrowserFailure[] {
  return failures.filter(
    (failure) => !(failure.kind === 'response' && isBatchPageUrl(new URL(failure.url))),
  );
}

async function verifyMetricRows(page: Page, columns: number) {
  const dialog = page.getByRole('dialog');
  const tops = await dialog.locator('.ib-kpi__value').evaluateAll((values) =>
    values.map((value) => Math.round(value.getBoundingClientRect().top)),
  );
  expect(tops.filter((top) => top === tops[0])).toHaveLength(columns);
  const body = dialog.locator('.ib-modal__body');
  expect(await body.evaluate((element) => element.scrollWidth <= element.clientWidth)).toBe(true);
}
