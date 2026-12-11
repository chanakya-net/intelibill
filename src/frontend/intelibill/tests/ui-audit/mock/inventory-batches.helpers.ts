import { expect, type Page } from '@playwright/test';
import {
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
import { mockExternalRequests, type BrowserFailure } from '../support/audit-page';
import { batchPage, isBatchPageUrl } from '../fixtures/batch-directory.fixture';
import { chooseStatusFilter } from './filter.helpers';

export async function assertEditBatchDialogPalette(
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

export async function assertCountStockDialogPalette(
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

export const LONG_BATCH = createBatch('1', {
  itemName:
    'Extraordinarily long inventory item name that must remain inside a compact mobile batch card',
  barcode: 'LONG-BARCODE-1234567890123456789012345678901234567890',
  batchNumber: 'LONG-BATCH-NUMBER-1234567890123456789012345678901234567890',
});
export const BATCHES = [
  LONG_BATCH,
  createBatch('2', {
    itemName: 'Voided inventory batch',
    isVoided: true,
    createdAt: '2026-07-28T00:00:00.000Z',
  }),
  createBatch('3', { itemName: 'Active stock batch', createdAt: '2026-07-27T00:00:00.000Z' }),
];
export const DENSE_BATCHES = Array.from({ length: 12 }, (_, index) =>
  index === 0
    ? LONG_BATCH
    : createBatch(String(index + 1), { itemName: `Dense batch item ${index + 1}` }),
);

export async function openBatches(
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

export async function assertBounds(page: Page, selector: string): Promise<void> {
  const outsideViewport = await page.locator(selector).evaluateAll((elements) =>
    elements.some((element) => {
      const box = element.getBoundingClientRect();
      return box.left < 0 || box.right > innerWidth;
    }),
  );

  expect(outsideViewport).toBe(false);
}

export async function assertDesktopHorizontalScroll(page: Page): Promise<void> {
  const tableContainer = page.locator('.ib-table-wrap');
  const styles = await tableContainer.evaluate((element) => getComputedStyle(element).overflowX);

  expect(styles).toMatch(/auto|scroll/);
  await expect
    .poll(() => tableContainer.evaluate((element) => element.scrollWidth > element.clientWidth))
    .toBe(true);
}

export async function assertDesktopCellsBounded(page: Page): Promise<void> {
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

export async function assertCardContentsBounded(card: ReturnType<Page['locator']>): Promise<void> {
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

export async function selectBatchStatus(page: Page, label: string): Promise<void> {
  await chooseStatusFilter(page, 'batch-status', label);
}

export async function selectBatchDate(page: Page, inputId: string, isoDate: string): Promise<void> {
  await page.locator(`input#${inputId}`).fill(isoDate);
}

export function filterBatchRequestFailures(failures: readonly BrowserFailure[]): BrowserFailure[] {
  return failures.filter(
    (failure) => !(failure.kind === 'response' && isBatchPageUrl(new URL(String(failure.url)))),
  );
}

export async function verifyMetricRows(page: Page, columns: number) {
  const dialog = page.getByRole('dialog');
  const tops = await dialog.locator('.ib-kpi__value').evaluateAll((values) =>
    values.map((value) => Math.round(value.getBoundingClientRect().top)),
  );
  expect(tops.filter((top) => top === tops[0])).toHaveLength(columns);
  const body = dialog.locator('.ib-modal__body');
  expect(await body.evaluate((element) => element.scrollWidth <= element.clientWidth)).toBe(true);
}
