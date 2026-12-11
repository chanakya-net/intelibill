import { join } from 'node:path';
import { chromium, expect, test } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { SHELL_ENGLISH_VIEWPORTS, SHELL_LOCALE_VIEWPORTS } from '../fixtures/shell.fixture';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  compareScreenshot,
  isBaselineRequired,
  isBaselineUpdateEnabled,
  waitForStablePage,
} from '../support/audit-page';
import { PALETTE_MODE_MATRIX } from '../fixtures/palette-audit.helper';
import { createInventoryScenario, DENSE_INVENTORY_ITEMS, INVENTORY_ITEMS, LONG_INVENTORY_ITEM } from '../fixtures/inventory.fixture';
import {
  openInventory,
  representationFor,
  emptyStateFor,
  rowsFor,
  ITEMS_URL,
  selectStatus,
  assertDesktopActionsAndLongValues,
  assertNoPageOverflow,
  assertWithinViewport,
  openAddDialog,
  submitDialog,
  barcodeScannerButton,
  assertDialogFits,
  fillAddDialog,
  listingFor,
  openEditDialog,
  BROWSER_TYPES,
  withInventoryMatrixPage,
  PALETTE_INVENTORY_ITEMS,
  assertPopulatedInventoryPalette,
  assertAddDialogLivePalette,
  assertInventorySkeletonPalette,
} from './inventory-list.helpers';

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('inventory-list', () => {
  test('separates loading, empty, populated, and catalog API error states', async ({
    page,
  }, testInfo) => {
    const loading = createInventoryScenario({ apiState: 'loading' });
    await openInventory(page, loading);
    await expect(page.locator('.inventory-page')).toBeVisible();
    await expect(representationFor(page, testInfo.project.name)).toBeVisible();
    await expect(page.locator('app-inventory-filter-bar')).toBeHidden();

    await openInventory(page, createInventoryScenario({ items: [] }));
    await expect(emptyStateFor(page, testInfo.project.name)).toBeVisible();
    await expect(page.locator('app-inventory-filter-bar')).toBeVisible();

    await openInventory(page, createInventoryScenario({ items: INVENTORY_ITEMS }));
    await expect(rowsFor(page, testInfo.project.name)).toHaveCount(INVENTORY_ITEMS.length);

    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('503'),
      ignoreResponse: (response) =>
        response.url().startsWith(ITEMS_URL) && response.status() === 503,
    });
    try {
      await openInventory(page, createInventoryScenario({ apiState: 'error' }));
      await expect(page.locator('.inventory-page .error')).toBeVisible();
      await expect(page.locator('app-inventory-filter-bar')).toBeHidden();
      await expect(emptyStateFor(page, testInfo.project.name)).toHaveCount(0);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('filters, paginates, scans, and renders desktop/mobile dense content correctly', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page);
    try {
      await page.setViewportSize({ width: 1440, height: 900 });
      await openInventory(page, createInventoryScenario({ items: INVENTORY_ITEMS }));

      await selectStatus(page, 'Active', 'active');
      await expect(rowsFor(page, testInfo.project.name)).toHaveCount(3);

      await selectStatus(page, 'Inactive', 'inactive');
      await expect(page.locator('.desktop-table tbody')).toContainText('Inactive product');

      await selectStatus(page, 'Out of Stock', 'critical');
      await expect(page.locator('.desktop-table tbody')).toContainText('Critical stock product');

      await openInventory(page, createInventoryScenario({ items: DENSE_INVENTORY_ITEMS }));
      const search = page.getByPlaceholder(/Search by product name or barcode/i);
      await search.fill('long-barcode');
      await expect(page.locator('.desktop-table tbody tr')).toHaveCount(1);
      await expect(page.locator('.desktop-table')).toContainText(LONG_INVENTORY_ITEM.name);
      await search.fill('');
      await expect(page.locator('.desktop-table tbody tr')).toHaveCount(20);
      const densePageRequest = page.waitForRequest((request) => {
        if (request.method() !== 'GET') return false;
        const requestUrl = new URL(request.url());
        return requestUrl.pathname === '/api/items' && requestUrl.searchParams.get('pageNumber') === '2';
      });
      await page.locator('.desktop-table .ib-pagination__controls button').last().click();
      await densePageRequest;
      await expect(page.locator('.desktop-table tbody')).toContainText('Dense inventory product 21');

      await selectStatus(page, 'Active', 'active');
      await expect(page.locator('.desktop-table tbody')).toContainText('Dense inventory product 1');
      await expect(page.locator('.desktop-table tbody')).not.toContainText('Dense inventory product 21');
      await assertDesktopActionsAndLongValues(page);

      await openInventory(page, createInventoryScenario({ items: INVENTORY_ITEMS }));
      await page.setViewportSize({ width: 360, height: 800 });
      await openInventory(page, createInventoryScenario({ items: INVENTORY_ITEMS }));
      await expect(page.locator('.mobile-grid-container')).toBeVisible();
      await expect(page.locator('.product-card-item')).toHaveCount(4);

      await selectStatus(page, 'Inactive', 'inactive');
      await expect(page.locator('.product-card-item')).toHaveCount(1);
      await expect(page.locator('.product-card-item')).toContainText('Inactive product');
      await selectStatus(page, 'Active', 'active');
      await expect(page.locator('.product-card-item')).toHaveCount(3);

      const card = page
        .locator('.product-card-item')
        .filter({ hasText: LONG_INVENTORY_ITEM.name })
        .first();
      await expect(card).toBeVisible();
      await assertNoPageOverflow(page);
      await assertWithinViewport(card, page);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps add and edit overlays usable through validation, scanner, and mutation errors', async ({
    page,
  // eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
  }) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('409'),
      ignoreResponse: (response) =>
        response.url().startsWith(ITEMS_URL) && response.status() === 409,
    });
    try {
      await page.setViewportSize({ width: 360, height: 800 });
      await openInventory(
        page,
        createInventoryScenario({ items: INVENTORY_ITEMS, scannerState: 'detected' }),
      );
      await expect(page.getByRole('button', { name: /Add New Product/i })).toBeVisible();

      const addDialog = await openAddDialog(page);
      await submitDialog(addDialog, /Add New Product/i);
      await expect(addDialog.locator('.ib-field:has(#add-product-name) .ib-field__error')).toBeVisible();
      await expect(
        addDialog.locator('.ib-field:has(app-inventory-barcode-field) .ib-field__error'),
      ).toBeVisible();
      const addScannerButton = barcodeScannerButton(addDialog);
      await expect(addScannerButton).toBeVisible();
      await addScannerButton.click();
      await expect(page.locator('.scanner-preview-shell')).toBeVisible();
      await expect(page.locator('.scanner-error')).toBeHidden();
      await assertDialogFits(page);
      await page.keyboard.press('Escape');
      await expect(page.locator('app-inventory-barcode-field input')).toHaveValue('SCANNED-AUDIT-001');
      await expect(page.locator('.cdk-overlay-pane.barcode-scanner-dialog .scanner-preview-shell')).toHaveCount(0);

      await fillAddDialog(page);
      await page.locator('app-inventory-barcode-field input').fill('EXISTING-BARCODE');
      await page.getByRole('button', { name: /Generate/i }).click();
      await expect(page.locator('.barcode-replace-confirm')).toBeVisible();
      await page.getByRole('button', { name: /Keep current/i }).click();
      await expect(page.locator('app-inventory-barcode-field input')).toHaveValue('EXISTING-BARCODE');
      await assertDialogFits(page);
      await page.locator('.ib-modal__footer-end button').first().click();

      await openInventory(
        page,
        createInventoryScenario({ items: INVENTORY_ITEMS, mutationState: 'error' }),
      );
      const failingAddDialog = await openAddDialog(page);
      await fillAddDialog(page);
      await submitDialog(failingAddDialog, /Add New Product/i);
      await expect(page.getByRole('alert')).toBeVisible();
      await expect(
        failingAddDialog.locator('.ib-field:has(app-inventory-barcode-field) .ib-field__error'),
      ).toBeHidden();
      await expect(listingFor(page)).toBeVisible();
      await expect(page.locator('app-inventory-filter-bar')).toBeVisible();
      await expect(page.locator('.desktop-table tbody')).toContainText('Fresh milk');

      await page.locator('.ib-modal__footer-end button').first().click();
      await expect(page.locator('[role="dialog"] .ib-modal:visible')).toHaveCount(0);

      const closingAddDialog = await openAddDialog(page);
      await fillAddDialog(page);
      await submitDialog(closingAddDialog, /Add New Product/i);
      await page.keyboard.press('Escape');
      await expect(page.locator('.cdk-overlay-pane.barcode-scanner-dialog .scanner-preview-shell')).toHaveCount(0);
      await expect(page.locator('.inventory-page .error')).toHaveCount(0);

      await page.setViewportSize({ width: 1440, height: 900 });
      await page.reload();
      await waitForStablePage(page);
      const editDialog = await openEditDialog(page);
      await editDialog.locator('#edit-product-name').fill('');
      await editDialog.locator('app-inventory-barcode-field input').fill('');
      await submitDialog(editDialog, /Save/i);
      await expect(
        editDialog.locator('.ib-field:has(#edit-product-name) .ib-field__error'),
      ).toBeVisible();
      await expect(
        editDialog.locator('.ib-field:has(app-inventory-barcode-field) .ib-field__error'),
      ).toBeVisible();
      await expect(barcodeScannerButton(editDialog)).toBeVisible();

      await editDialog.locator('#edit-product-name').fill('Fresh milk retry');
      await editDialog.locator('app-inventory-barcode-field input').fill('DUPLICATE-001');
      await submitDialog(editDialog, /Save/i);
      await expect(page.getByRole('alert')).toBeVisible();
      await expect(page.locator('#edit-product-name')).toHaveValue('Fresh milk retry');
      await expect(page.locator('.inventory-page')).toBeVisible();
      await expect(page.locator('.ib-modal__footer-end button').first()).toBeEnabled();
      await expect(page.locator('.ib-modal__footer-end button').last()).toBeEnabled();
      await assertDialogFits(page);

      await page.keyboard.press('Escape');
      await expect(listingFor(page)).toBeVisible();

      await openInventory(
        page,
        createInventoryScenario({ items: INVENTORY_ITEMS, scannerState: 'detected' }),
      );
      const detectedEditDialog = await openEditDialog(page);
      await expect(barcodeScannerButton(detectedEditDialog)).toBeVisible();
      await barcodeScannerButton(detectedEditDialog).click();
      await expect(page.locator('.scanner-preview-shell')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.locator('app-inventory-barcode-field input')).toHaveValue('SCANNED-AUDIT-001');
      await expect(page.locator('.ib-modal__footer-end button').last()).toBeEnabled();
      await expect(page.locator('.ib-modal__footer-end button').first()).toBeEnabled();
      await page.keyboard.press('Escape');

      await openInventory(
        page,
        createInventoryScenario({ items: INVENTORY_ITEMS, scannerState: 'error' }),
      );
      const errorScannerAddDialog = await openAddDialog(page);
      await barcodeScannerButton(errorScannerAddDialog).click();
      const scannerError = page.locator('.scanner-error:visible');
      await expect(scannerError).toBeVisible();
      await expect(scannerError).toHaveText(/\S+/);
      await assertDialogFits(page);
      await page.keyboard.press('Escape');
      await expect(scannerError).toHaveCount(0);
      await errorScannerAddDialog.locator('.ib-modal__footer-end button').first().click();
      await expect(errorScannerAddDialog).toBeHidden();

      await openInventory(page, createInventoryScenario({ role: 'Staff', items: INVENTORY_ITEMS }));
      await expect(page.locator('.inventory-header__actions button.ib-btn--primary')).toHaveCount(0);
      await expect(page.locator('.desktop-table .action-buttons button')).toHaveCount(0);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  // eslint-disable-next-line no-empty-pattern -- Playwright requires destructuring before the testInfo argument.
  test('keeps English and locale matrix paths usable with overlays', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual locale/browser matrix');
    test.setTimeout(720_000);

    for (const browserType of BROWSER_TYPES) {
      for (const viewport of SHELL_ENGLISH_VIEWPORTS) {
        await withInventoryMatrixPage(browserType, viewport, 'en-IN');
      }
    }
    for (const locale of SUPPORTED_LANGUAGES) {
      for (const viewport of SHELL_LOCALE_VIEWPORTS) {
        await withInventoryMatrixPage(chromium, viewport, locale);
      }
    }
  });

  for (const mode of ['light', 'dark'] as const) {
    test(`matches IB-Default baseline @ib-default-baseline ${mode}`, async ({ page }, testInfo) => {
      const collector = collectBrowserFailures(page);
      const viewportName = testInfo.project.name.includes('mobile') ? 'mobile' : 'desktop';
      const requireBaseline = isBaselineRequired(process.env);
      try {
        await openInventory(
          page,
          createInventoryScenario({ items: PALETTE_INVENTORY_ITEMS, theme: mode }),
        );
        await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
        await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');
        await expect(rowsFor(page, testInfo.project.name)).toHaveCount(PALETTE_INVENTORY_ITEMS.length);
        await expect(representationFor(page, testInfo.project.name)).toContainText('₹340.00');
        await expect(representationFor(page, testInfo.project.name)).toContainText('Low stock rice');

        const baselinePath = join(
          process.cwd(),
          '.ui-audit',
          'baselines',
          `inventory-ib-default-${viewportName}-${mode}.png`,
        );
        const screenshot = await compareScreenshot({
          page,
          baselinePath,
          updateBaseline: isBaselineUpdateEnabled(process.env),
          requireBaseline,
        });
        if (requireBaseline) {
          expect(screenshot.status).toBe('matched');
        }
        assertNoUnexpectedBrowserFailures(collector.failures);
      } finally {
        collector.dispose();
      }
    });
  }

  for (const { spec, mode } of PALETTE_MODE_MATRIX) {
    test(`themes populated inventory, stock badges, and open add dialog @palette-matrix ${spec.id} ${mode}`, async ({
      page,
    }, testInfo) => {
      const collector = collectBrowserFailures(page);
      const isMobile = testInfo.project.name === 'chromium-mobile';
      try {
        await assertPopulatedInventoryPalette(page, spec, mode, isMobile);
        await assertAddDialogLivePalette(page, spec, mode);
        await assertInventorySkeletonPalette(page, spec, mode);
        assertNoUnexpectedBrowserFailures(collector.failures);
      } finally {
        collector.dispose();
      }
    });
  }
});
