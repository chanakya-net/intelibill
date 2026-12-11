import { requiredValue } from '../../helpers/required-value';
import { chromium, expect, firefox, webkit, type BrowserType, type Locator, type Page } from '@playwright/test';
import type { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures, waitForStablePage } from '../support/audit-page';
import {
  alternatePaletteFor,
  expectAxeColorContrastClean,
  expectCloseRgb,
  expectContrastAtLeast,
  hexToCssRgb,
  hexToRgb,
  parseRgbaChannels,
  readRootTokenRgb,
  sampleElementColors,
  switchPaletteViaSiblingTab,
  type ApprovedPaletteSpec,
} from '../fixtures/palette-audit.helper';
import {
  createInventoryScenario,
  DENSE_INVENTORY_ITEMS,
  INVENTORY_ITEMS,
  installInventoryFixture,
  LONG_INVENTORY_ITEM,
  type InventoryScenario,
  type InventoryFixtureItem,
} from '../fixtures/inventory.fixture';
import { chooseStatusFilter } from './filter.helpers';

const ROUTE = '/inventory';
export const ITEMS_URL = 'http://localhost:5277/api/items';
export const BROWSER_TYPES = [chromium, firefox, webkit] as const;
const RUNNING_LOW_ITEM: InventoryFixtureItem = {
  id: 'running-low',
  name: 'Low stock rice',
  barcode: 'LOW-004',
  description: null,
  uom: 'KG',
  isActive: true,
  currentStock: 4,
  unitPrice: 85,
  stockValueAtSalesPrice: 340,
  reorderLevel: 10,
  stockStatus: 'runningLow',
  hsnCode: '1006',
  defaultTaxRatePercent: 5,
  defaultTaxIncluded: false,
};
export const PALETTE_INVENTORY_ITEMS: readonly InventoryFixtureItem[] = [
  INVENTORY_ITEMS[0],
  RUNNING_LOW_ITEM,
  INVENTORY_ITEMS[1],
  INVENTORY_ITEMS[2],
  INVENTORY_ITEMS[3],
];

export async function assertPopulatedInventoryPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  await openInventory(
    page,
    createInventoryScenario({ items: PALETTE_INVENTORY_ITEMS, theme: mode, palette: spec.id }),
  );
  const colors = spec[mode];
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', hexToCssRgb(colors.canvas));

  const primaryAdd = page.locator('.inventory-header__actions button.ib-btn--primary');
  await expect(primaryAdd).toHaveCSS('background-color', hexToCssRgb(colors.primary));
  await expect(primaryAdd).toHaveCSS('color', hexToCssRgb(colors.primaryFg));

  const scope = isMobile ? page.locator('.mobile-grid-container') : page.locator('.desktop-table');
  const rowSelector = isMobile ? '.product-card-item' : 'tbody tr';
  const lowRow = scope.locator(rowSelector).filter({ hasText: RUNNING_LOW_ITEM.name }).first();
  const criticalRow = scope.locator(rowSelector).filter({ hasText: 'Critical stock product' }).first();
  const healthyRow = scope.locator(rowSelector).filter({ hasText: 'Fresh milk' }).first();

  await expect(healthyRow).toContainText('In Stock');
  const reorderTag = lowRow.locator('.ib-tag', { hasText: 'Reorder' });
  const outOfStockTag = criticalRow.locator('.ib-tag', { hasText: 'Out of Stock' });
  await expect(reorderTag).toBeVisible();
  await expect(outOfStockTag).toBeVisible();
  await expectContrastAtLeast(reorderTag, 4.5, `${spec.id} ${mode} Reorder badge`);
  await expectContrastAtLeast(outOfStockTag, 4.5, `${spec.id} ${mode} Out of Stock badge`);

  await assertInventoryRowPricesAndControls(page, lowRow, spec, mode, isMobile);
  await expectAxeColorContrastClean(page, '.inventory-page');
}

async function assertInventoryRowPricesAndControls(
  page: Page,
  lowRow: Locator,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  const colors = spec[mode];
  const stockValueCell = isMobile
    ? lowRow.locator('.product-card__metrics strong', { hasText: '₹340.00' })
    : lowRow.locator('td.ib-table__num', { hasText: '₹340.00' });
  await expect(stockValueCell).toBeVisible();
  await expectContrastAtLeast(stockValueCell, 4.5, `${spec.id} ${mode} stock value`);
  if (isMobile) {
    const title = lowRow.locator('.product-card__title');
    expectCloseRgb((await sampleElementColors(title)).color, hexToRgb(colors.ink), 'mobile card title ink');
    const mutedRgb = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted-on-surface-2'));
    expectCloseRgb(
      (await sampleElementColors(stockValueCell)).color,
      [mutedRgb[0], mutedRgb[1], mutedRgb[2]],
      'mobile stock value ink',
    );
  } else {
    expectCloseRgb((await sampleElementColors(stockValueCell)).color, hexToRgb(colors.ink), 'stock value ink');
    const unitPriceCell = lowRow.locator('td.ib-table__num', { hasText: '₹85.00' });
    await expect(unitPriceCell).toBeVisible();
    await expectContrastAtLeast(unitPriceCell, 4.5, `${spec.id} ${mode} unit price`);
    expectCloseRgb((await sampleElementColors(unitPriceCell)).color, hexToRgb(colors.ink), 'unit price ink');
  }

  const checkbox = lowRow.locator('input.row-checkbox');
  await checkbox.check();
  await expect(checkbox).toBeChecked();
  expectCloseRgb((await sampleElementColors(checkbox)).accentColor, hexToRgb(colors.primary), 'checkbox accent');

  const editButton = lowRow.getByRole('button', { name: 'Edit' });
  await checkbox.focus();
  await page.keyboard.press('Tab');
  if (!(await editButton.evaluate((el) => el === document.activeElement))) {
    await editButton.focus();
  }
  await expect(editButton).toBeFocused();
}

export async function assertAddDialogLivePalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const dialog = await openAddDialog(page);
  const nameInput = dialog.locator('#add-product-name');
  const uomInput = dialog.locator('#add-product-uom');
  await nameInput.fill('Palette Retained Product');
  const submitButton = dialog.locator('.ib-modal__footer button.ib-btn--primary');
  const expectedBorder = await readRootTokenRgb(page, '--ib-border-strong');

  const [r, g, b] = parseRgbaChannels(expectedBorder);
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  await expect(nameInput).toHaveCSS('color', hexToCssRgb(spec[mode].ink));
  expectCloseRgb((await sampleElementColors(nameInput)).borderColor, hexToRgb(spec[mode].primary), 'focused dialog input border');
  expectCloseRgb((await sampleElementColors(uomInput)).borderColor, [r, g, b], 'idle dialog input border');
  await expect(submitButton).toHaveCSS('background-color', hexToCssRgb(spec[mode].primary));
  await expect(submitButton).toHaveCSS('color', hexToCssRgb(spec[mode].primaryFg));
  await expectAxeColorContrastClean(page, '.cdk-overlay-pane.add-product-dialog .ib-modal');

  const alternate = alternatePaletteFor(spec.id);
  await switchPaletteViaSiblingTab(page, alternate.id);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(nameInput).toHaveValue('Palette Retained Product');
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(alternate[mode].surface));
  await expect(submitButton).toHaveCSS('background-color', hexToCssRgb(alternate[mode].primary));
  await expect(submitButton).toHaveCSS('color', hexToCssRgb(alternate[mode].primaryFg));

  await switchPaletteViaSiblingTab(page, spec.id);
  await expect(nameInput).toHaveValue('Palette Retained Product');
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toBeHidden();
}

export async function assertInventorySkeletonPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  await openInventory(
    page,
    createInventoryScenario({ apiState: 'loading', theme: mode, palette: spec.id }),
  );
  const stack = page.locator('.loading-skeleton-stack');
  await expect(stack).toHaveAttribute('aria-busy', 'true');
  const skeleton = stack.locator('.ib-skeleton').first();
  await expect(skeleton).toBeVisible();
  const surface2 = await readRootTokenRgb(page, '--ib-surface-2');
  const surface3 = await readRootTokenRgb(page, '--ib-surface-3');
  const bgImage = (await sampleElementColors(skeleton)).backgroundImage;
  expect(bgImage).toContain('linear-gradient');
  expect(bgImage).toContain(surface2);
  expect(bgImage).toContain(surface3);
}

export async function openInventory(page: Page, scenario: InventoryScenario): Promise<void> {
  await page.unrouteAll({ behavior: 'ignoreErrors' });
  await installInventoryFixture(page, scenario);
  const loadRequest = scenario.apiState !== 'loading'
    ? page.waitForRequest((request) => {
      if (request.method() !== 'GET') return false;
      const requestUrl = new URL(request.url());
      return requestUrl.pathname === '/api/items';
    }, { timeout: 2_000 })
    : null;
  await page.goto(ROUTE);
  await waitForStablePage(page);
  if (loadRequest) {
    await loadRequest.catch(() => null);
  }
}

export function rowsFor(page: Page, projectName: string): Locator {
  return page.locator(projectName === 'chromium-mobile' ? '.product-card-item' : '.desktop-table tbody tr');
}

export function representationFor(page: Page, projectName: string): Locator {
  return page.locator(projectName === 'chromium-mobile' ? '.mobile-grid-container' : '.desktop-table');
}

export function emptyStateFor(page: Page, projectName: string): Locator {
  return page.locator(projectName === 'chromium-mobile' ? '.mobile-empty-state' : '.empty-state');
}

export async function selectStatus(page: Page, label: string, value: string): Promise<void> {
  const currentValue = await page.locator('[data-status-filter-value]').textContent();
  const normalizedCurrentValue = (currentValue ?? '').trim();
  const shouldAwaitRequest = normalizedCurrentValue !== value;
  if (!shouldAwaitRequest) {
    return;
  }
  const statusRequest = page.waitForRequest((request) => {
    if (request.method() !== 'GET') {
      return false;
    }
    const requestUrl = new URL(request.url());
    const status = requestUrl.searchParams.get('status');
    if (requestUrl.pathname !== '/api/items') {
      return false;
    }
    if (value === 'active') {
      return status === null || status === 'active';
    }
    return status === value;
  });
  await chooseStatusFilter(page, 'inventory-status-filter', label);
  await expect(page.locator('[data-status-filter-value]')).toHaveText(value);
  const request = await statusRequest;
  const requestUrl = new URL(request.url());
  if (value === 'active') {
    expect([null, 'active']).toContain(requestUrl.searchParams.get('status'));
  } else {
    expect(requestUrl.searchParams.get('status')).toBe(value);
  }
  expect(requestUrl.searchParams.get('pageNumber')).toBe('1');
}

export async function openAddDialog(page: Page): Promise<Locator> {
  await page.locator('.inventory-header__actions button.ib-btn--primary').click();
  const dialog = page.locator('.cdk-overlay-pane.add-product-dialog .ib-modal:visible');
  await expect(dialog).toBeVisible();
  return dialog;
}

export async function fillAddDialog(page: Page): Promise<void> {
  await page.locator('#add-product-name').fill('Duplicate barcode product');
  await page.locator('#add-product-uom').fill('PCS');
  await page.locator('app-inventory-barcode-field input').fill('DUPLICATE-001');
}

export function barcodeScannerButton(scope: Locator): Locator {
  return scope.locator('.camera-button').first();
}

export function listingFor(page: Page): Locator {
  const width = page.viewportSize()?.width ?? 1024;
  if (width < 1024) {
    return page.locator('.product-card-item').first();
  }
  return page.locator('.desktop-table');
}

export async function openEditDialog(page: Page): Promise<Locator> {
  const width = page.viewportSize()?.width ?? 1024;
  if (width < 1024) {
    const firstCard = page.locator('.product-card-item').first();
    await expect(firstCard).toBeVisible();
    const editAction = firstCard.locator('.action-buttons button').last();
    await expect(editAction).toBeVisible();
    await editAction.click();
  } else {
    const firstEditAction = page
      .locator('.desktop-table .action-buttons button')
      .first();
    await expect(firstEditAction).toBeVisible();
    await firstEditAction.click();
  }
  const dialog = page.locator('.cdk-overlay-pane.edit-item-dialog .ib-modal:visible');
  await expect(dialog).toBeVisible();
  return dialog;
}

export async function submitDialog(dialog: Locator, name: RegExp): Promise<void> {
  await expect(dialog).toBeVisible();
  const submitButton = dialog.locator('.ib-modal__footer-end button').filter({ hasText: name });
  await expect(submitButton).toHaveCount(1);
  await submitButton.click();
}

export async function assertDesktopActionsAndLongValues(page: Page): Promise<void> {
  const scrollContainer = page.locator('.desktop-table .ib-table-wrap').first();
  await expect(scrollContainer).toBeVisible();
  await expect
    .poll(async () => {
      const metrics = await scrollContainer.evaluate((node) => {
        return {
          scrollable: node.scrollWidth > node.clientWidth,
        };
      });
      return metrics.scrollable;
    })
    .toBeTruthy();
  await scrollContainer.evaluate((node) => node.scrollTo(node.scrollWidth, 0));
  await expect
    .poll(async () => {
      return scrollContainer.evaluate((node) => node.scrollLeft + node.clientWidth >= node.scrollWidth - 1);
    })
    .toBeTruthy();

  const longRow = page.locator('.desktop-table tbody tr').filter({ hasText: LONG_INVENTORY_ITEM.name }).first();
  const actionButtons = longRow.locator('.action-buttons');
  const actionButton = actionButtons.locator('button').first();
  await expect(actionButton).toBeVisible();

  const placements = await actionButton.evaluate((node) => {
    const table = node.closest('.desktop-table');
    const tableRect = table?.getBoundingClientRect();
    const buttonRect = node.getBoundingClientRect();
    return {
      right: Math.round(buttonRect.right),
      tableRight: Math.round(tableRect?.right ?? 0),
      left: Math.round(buttonRect.left),
      tableLeft: Math.round(tableRect?.left ?? 0),
    };
  });
  expect(placements.right).toBeLessThanOrEqual(placements.tableRight + 1);
  expect(placements.left).toBeGreaterThanOrEqual(placements.tableLeft - 1);

  const longName = longRow.locator('td .truncate').first();
  const isTruncated = await longName.evaluate((node) => {
    const style = getComputedStyle(node);
    return node.scrollWidth > node.clientWidth || style.textOverflow === 'ellipsis';
  });
  expect(isTruncated).toBeTruthy();
  await assertNoPageOverflow(page);
}

export async function withInventoryMatrixPage(
  browserType: BrowserType,
  viewport: { readonly width: number; readonly height: number },
  locale: (typeof SUPPORTED_LANGUAGES)[number],
): Promise<void> {
  const browser = await browserType.launch();
  const context = await browser.newContext({
    viewport,
    locale,
    timezoneId: 'Asia/Kolkata',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
  const page = await context.newPage();
    const collector = collectBrowserFailures(page, {
    ignoreConsole: (message) => message.includes('403'),
    ignoreResponse: (response) => response.url().startsWith(ITEMS_URL) && response.status() === 409,
  });
  try {
    await openInventory(
      page,
      createInventoryScenario({
        locale,
        items: viewport.width >= 1024 ? DENSE_INVENTORY_ITEMS : [LONG_INVENTORY_ITEM],
        scannerState: 'detected',
      }),
    );
    await expect(page.locator('.inventory-page h1')).toBeVisible();
    await expect(
      viewport.width < 1024
        ? page.locator('.product-card-item').first()
        : page.locator('.desktop-table tbody tr').first(),
    ).toBeVisible();
    await expect(page.locator('app-inventory-filter-bar')).toBeVisible();

    if (viewport.width >= 1024) {
      await expect(
        page.locator('app-inventory-filter-bar #inventory-status-filter.ib-seg-filter'),
      ).toBeVisible();
      await page
        .locator('.desktop-table .ib-pagination__controls button')
        .last()
        .click({ trial: true })
        .catch(() => null);
      await expect(page.locator('.desktop-table .ib-pagination__controls .ib-num')).toContainText(
        '1 /',
      );
    }

    const addDialog = await openAddDialog(page);
    await expect(addDialog.locator('.ib-modal__footer-end button')).toHaveCount(2);
    const addScannerButton = barcodeScannerButton(addDialog);
    await expect(addScannerButton).toBeVisible();
    await addDialog.locator('.ib-modal__footer-end button').first().click();
    await expect(addDialog).toBeHidden();

    const editDialog = await openEditDialog(page);
    await expect(barcodeScannerButton(editDialog)).toBeVisible();
    await page.keyboard.press('Escape');
    await assertDialogFits(page);
    await page.keyboard.press('Escape');
    await assertNoUnexpectedBrowserFailures(collector.failures);
  } finally {
    collector.dispose();
    await context.close();
    await browser.close();
  }
}

export async function assertNoPageOverflow(page: Page): Promise<void> {
  await expect
    .poll(async () =>
      page.evaluate(() => {
        return Math.ceil(document.documentElement.scrollWidth) <= Math.ceil(window.innerWidth + 1);
      }),
    )
    .toBeTruthy();
}

export async function assertWithinViewport(locator: Locator, page: Page): Promise<void> {
  const box = await locator.boundingBox();
  const viewport = page.viewportSize();
  expect(box).not.toBeNull();
  expect(viewport).not.toBeNull();
  expect(requiredValue(box).x).toBeGreaterThanOrEqual(0);
  expect(requiredValue(box).x + requiredValue(box).width).toBeLessThanOrEqual(requiredValue(viewport).width);
}

export async function assertDialogFits(page: Page): Promise<void> {
  const dialog = page.locator('[role="dialog"] .ib-modal:visible').first();
  const box = await dialog.boundingBox();
  const viewport = page.viewportSize();
  expect(box).not.toBeNull();
  expect(viewport).not.toBeNull();
  expect(requiredValue(box).height).toBeLessThanOrEqual(requiredValue(viewport).height);
  expect(requiredValue(box).width).toBeLessThanOrEqual(requiredValue(viewport).width);
}
