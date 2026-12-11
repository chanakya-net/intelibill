import { join } from 'node:path';

import { expect, test, type Page } from '@playwright/test';

import {
  PALETTE_MODE_MATRIX,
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
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  compareScreenshot,
  isBaselineRequired,
  isBaselineUpdateEnabled,
} from '../support/audit-page';
import {
  SELLABLES,
  addBatchAt,
  addOfflineBatch,
  assertFitsViewport,
  assertNoHorizontalOverflow,
  installPosScenario,
  openBatchPicker,
  openPos,
} from './new-sale-pos.fixture';
import { seedOfflinePosSnapshot } from './new-sale-pos.offline-fixture';

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('new-sale-pos', () => {
  test('keeps the cart total visible while scrolling a long cart', async ({ page }) => {
    await installPosScenario(page);
    await openPos(page);
    await openBatchPicker(page);
    for (let index = 0; index < 8; index += 1) {
      await addBatchAt(page, index);
    }

    const viewport = page.locator('app-cart-table .ib-table-viewport');
    const total = viewport.locator('tfoot');
    await viewport.scrollIntoViewIfNeeded();
    await viewport.hover({ position: { x: 75, y: 80 } });
    await expect(total).toBeInViewport();
    const y = await total.evaluate((element) => Math.round(element.getBoundingClientRect().top));
    await page.mouse.wheel(0, 180);
    await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
    expect(await total.evaluate((element) => Math.round(element.getBoundingClientRect().top))).toBe(y);
  });

  test('keeps empty-cart search, quick tiles, and batch actions reachable', async ({ page }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installPosScenario(page);
      await openPos(page);

      await expect(page.locator('.empty-cart')).toBeVisible();
      await expect(page.locator('app-batch-search-bar input')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Search' })).toBeVisible();
      await expect(page.locator('app-batch-search-bar .batch-search-actions button')).toHaveCount(
        3,
      );
      await expect(page.getByRole('button', { name: 'Open Batch Picker' })).toBeVisible();

      await openBatchPicker(page);
      const dialog = page.locator('[role="dialog"] .ib-modal:visible');
      await expect(dialog.locator('.batch-option')).toHaveCount(SELLABLES.length);
      await assertFitsViewport(dialog);
      const duplicateTile = page
        .locator('.quick-product-tile')
        .filter({ hasText: 'Reusable audit product' });
      await expect(duplicateTile).toHaveCount(2);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('selects batches with arrow keys and adds the quantity with Enter', async ({ page }) => {
    await installPosScenario(page);
    await openPos(page);
    await openBatchPicker(page);

    const picker = page.getByRole('dialog', { name: 'Select a Batch' });
    const batches = picker.locator('.batch-option');
    const first = batches.first();
    const second = batches.nth(1);
    const batchNumber = await second.locator('.batch-option-id').innerText();
    await expect(first).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await expect(second).toBeFocused();
    await expect(second).toHaveAttribute('aria-pressed', 'true');
    await page.keyboard.press('ArrowUp');
    await expect(first).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Tab');

    const quantity = picker.getByRole('textbox', { name: /quantity/i });
    await expect(quantity).toBeFocused();
    await quantity.fill('26');
    await quantity.press('Enter');
    await expect(quantity).toHaveAttribute('aria-invalid', 'true');
    await expect(page.locator('.empty-cart')).toBeVisible();

    await quantity.fill('3');
    await quantity.press('Enter');
    await expect(picker).toBeHidden();
    await expect(page.locator('.cart-table')).toContainText(batchNumber);
    await expect(page.locator('.qty-controls app-quantity-field input')).toHaveValue('3');
  });

  test('adds the selected batch with Enter from the batch list', async ({ page }) => {
    await installPosScenario(page);
    await openPos(page);
    await openBatchPicker(page);

    const picker = page.getByRole('dialog', { name: 'Select a Batch' });
    const first = picker.locator('.batch-option').first();
    const batchNumber = await first.locator('.batch-option-id').innerText();
    await expect(first).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(picker).toBeHidden();
    await expect(page.locator('.cart-table')).toContainText(batchNumber);
    await expect(page.locator('.qty-controls app-quantity-field input')).toHaveValue('1');
  });

  test('keeps long products, picker choices, cart controls, and checkout reachable', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installPosScenario(page);
      await openPos(page);

      await openBatchPicker(page);
      const dialog = page.locator('[role="dialog"] .ib-modal:visible');
      await expect(dialog).toBeVisible();
      await expect(dialog.locator('.batch-option')).toHaveCount(SELLABLES.length);
      await expect(dialog).toContainText(SELLABLES[0].itemName);
      await assertFitsViewport(dialog);

      await addBatchAt(page, 0);
      await addBatchAt(page, 1);
      await addBatchAt(page, 2);
      await addBatchAt(page, 3);
      await expect(page.locator('.cart-table')).toContainText(SELLABLES[0].itemName);
      await expect(page.locator('.cart-item-name')).toHaveCount(4);
      await expect(page.locator('.summary-box')).toContainText('Total Due');

      await page.locator('.advanced-toggle button').first().click();
      await expect(page.locator('.advanced-line-edit').first()).toBeVisible();
      await assertNoHorizontalOverflow(page);
      await page.getByRole('button', { name: 'Record Sale' }).scrollIntoViewIfNeeded();
      await expect(page.getByRole('button', { name: 'Record Sale' })).toBeVisible();
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('renders feedback, confirmation, and action controls without viewport overflow', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installPosScenario(page);
      await openPos(page);

      await addBatchAt(page, 3, 3);
      await expect(page.locator('.qty-controls app-quantity-field input')).toHaveValue('3');
      await expect(page.locator('.cart-table')).toBeVisible();

      const customerName = page.locator('app-sale-customer-section input').first();
      await customerName.fill('Alexandria');
      await page.getByRole('option', { name: /Alexandria Cassandra Long Customer Name/ }).click();
      await expect(
        page.locator('app-sale-payment-section input[type="number"].ib-currency-input__control'),
      ).toHaveCount(2);
      const payment = page.locator('app-sale-payment-section');
      await expect(payment.locator('select')).toHaveCount(0);
      const upiPill = payment.locator('.payment-mode-pill', { hasText: 'UPI' });
      await upiPill.click();
      await expect(upiPill).toHaveAttribute('aria-pressed', 'true');
      const paymentInputs = payment.locator('input[type="number"].ib-currency-input__control');
      await paymentInputs.first().fill('100');
      await paymentInputs.first().press('Tab');
      await expect(upiPill).toHaveAttribute('aria-pressed', 'true');
      await expect(paymentInputs.first()).toHaveValue('100');
      await expect(paymentInputs.nth(1)).toHaveValue('237.5');

      const summary = page.locator('.summary-box');
      await expect(summary).toContainText('Subtotal₹286.02');
      await expect(summary).toContainText('Tax₹51.48');
      await expect(summary).toContainText('Discount-₹37.50');
      await expect(summary).toContainText('Total Due₹337.50');
      await expect(summary).toContainText('Balance Due₹237.50');

      await page.getByRole('button', { name: 'Record Sale' }).click();
      const confirmation = page.locator('[role="dialog"] .ib-modal:visible');
      await expect(confirmation).toContainText('Sale Recorded');
      await expect(confirmation.getByRole('button', { name: 'Print A4' })).toBeVisible();
      await expect(confirmation.getByRole('button', { name: 'Print Thermal' })).toBeVisible();
      await expect(confirmation.getByRole('button', { name: 'Done' })).toBeVisible();
      await assertFitsViewport(confirmation);

      await assertNoHorizontalOverflow(page);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps a product-search error visible and checkout actions reachable on mobile', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) =>
        message.includes('503') && message.includes('Failed to load resource'),
      ignoreResponse: (response) =>
        response.url().includes('/api/sales/sellables') && response.status() === 503,
    });
    try {
      await installPosScenario(page, { sellables: 'error' });
      await page.setViewportSize({ width: 360, height: 800 });
      await openPos(page);

      await page.locator('app-batch-search-bar input').fill('unavailable');
      await page.getByRole('button', { name: 'Search' }).click();
      await expect(page.locator('.new-sale-product-lookup .error')).toBeVisible();
      await expect(page.locator('.empty-cart')).toBeVisible();
      await page.getByRole('button', { name: 'Record Sale' }).scrollIntoViewIfNeeded();
      await expect(page.getByRole('button', { name: 'Record Sale' })).toBeDisabled();
      await assertNoHorizontalOverflow(page);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps dense carts and validation feedback usable on narrow screens', async ({ page }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installPosScenario(page);
      await page.setViewportSize({ width: 360, height: 800 });
      await openPos(page);

      await openBatchPicker(page);
      for (let index = 0; index < 8; index++) {
        await addBatchAt(page, index);
      }
      await expect(page.locator('.cart-item-name')).toHaveCount(8);
      await page.locator('.qty-controls').first().getByRole('button').nth(1).click();
      await expect(page.locator('.qty-controls app-quantity-field input').first()).toHaveValue('2');
      await page.locator('app-sale-customer-section input[type="tel"]').fill('bad-phone');
      await page.locator('app-sale-customer-section input[type="tel"]').blur();
      await expect(page.locator('app-sale-customer-section .error-hint')).toBeVisible();
      await page.getByRole('button', { name: 'Record Sale' }).scrollIntoViewIfNeeded();
      await assertNoHorizontalOverflow(page);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('uses IndexedDB-backed offline catalog, banner, and queued confirmation', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) =>
        message.includes('503') && message.includes('Failed to load resource'),
      ignoreResponse: (response) =>
        response.url().includes('/api/ping') && response.status() === 503,
    });
    try {
      await installPosScenario(page, { offline: true });
      await seedOfflinePosSnapshot(page);
      await openPos(page);

      await expect(page.locator('.status-chip')).toBeVisible();
      await expect(page.locator('.offline-status-banner')).toBeVisible();
      await expect(page.locator('app-sale-customer-section')).toContainText('cached');
      await page.locator('app-batch-search-bar input').fill('offline');
      await page.getByRole('button', { name: 'Search' }).click();
      await expect(page.locator('[role="dialog"] .ib-modal:visible .batch-option')).toHaveCount(1);
      await addOfflineBatch(page);
      await page.getByRole('button', { name: 'Record Sale' }).click();
      const confirmation = page.locator('[role="dialog"] .ib-modal:visible');
      await expect(confirmation).toContainText('Sale Queued for Sync');
      await expect(confirmation.getByRole('button', { name: 'Print A4' })).toBeVisible();
      await expect(confirmation.getByRole('button', { name: 'Print Thermal' })).toBeVisible();
      await expect(confirmation.getByRole('button', { name: 'Done' })).toBeVisible();
      await assertFitsViewport(confirmation);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  for (const mode of ['light', 'dark'] as const) {
    test(`matches IB-Default baseline @ib-default-baseline ${mode}`, async ({ page }, testInfo) => {
      const collector = collectBrowserFailures(page);
      const viewportName = testInfo.project.name.includes('mobile') ? 'mobile' : 'desktop';
      const requireBaseline = isBaselineRequired(process.env);
      try {
        await installPosScenario(page, { theme: mode });
        await openPos(page);
        await populateTaxedPosCart(page);
        await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
        await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');
        await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());

        const baselinePath = join(
          process.cwd(),
          '.ui-audit',
          'baselines',
          `new-sale-pos-ib-default-${viewportName}-${mode}.png`,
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
    test(`themes taxed POS cart, tender controls, and open batch picker @palette-matrix ${spec.id} ${mode}`, async ({
      page,
    }) => {
      const collector = collectBrowserFailures(page);
      try {
        const initial = alternatePaletteFor(spec.id);
        await installPosScenario(page, { theme: mode, palette: initial.id });
        await openPos(page);
        await populateTaxedPosCart(page);

        await assertLiveBatchPickerPaletteSwitch(page, spec, mode);
        await assertTaxedPosPaletteAndControls(page, spec, mode);
        await assertPosInvalidAndDisabledStates(page, spec, mode);
        assertNoUnexpectedBrowserFailures(collector.failures);
      } finally {
        collector.dispose();
      }
    });
  }
});

async function assertLiveBatchPickerPaletteSwitch(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const originalCartName = (await page.locator('.cart-item-name').first().textContent())?.trim() ?? '';
  expect(originalCartName.length).toBeGreaterThan(0);

  await openBatchPicker(page);
  const dialog = page.locator('[role="dialog"] .ib-modal:visible');
  await expect(dialog).toBeVisible();
  const secondOption = dialog.locator('.batch-option').nth(1);
  await secondOption.click();
  await expect(secondOption).toHaveClass(/selected/);
  const qtyInput = dialog.locator('app-quantity-field input');
  await qtyInput.focus();
  await expect(qtyInput).toBeFocused();

  await switchPaletteViaSiblingTab(page, spec.id);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(dialog).toBeVisible();
  await expect(secondOption).toHaveClass(/selected/);
  await expect(qtyInput).toBeFocused();
  await expect(dialog).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  expectCloseRgb(
    (await sampleElementColors(secondOption)).borderColor,
    hexToRgb(spec[mode].primary),
    `${spec.id} ${mode} selected batch option border`,
  );
  const priceLabel = secondOption.locator('.batch-option-amount');
  await expectContrastAtLeast(priceLabel, 4.5, `${spec.id} ${mode} batch picker price`);
  const addToCart = dialog.getByRole('button', { name: 'Add to Cart' });
  await expect(addToCart).toHaveCSS('background-color', hexToCssRgb(spec[mode].primary));
  await expect(addToCart).toHaveCSS('color', hexToCssRgb(spec[mode].primaryFg));

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(page.locator('.cart-table')).toContainText(originalCartName);
  await expect(page.locator('.qty-controls app-quantity-field input')).toHaveValue('3');
}

async function assertTaxedPosPaletteAndControls(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const colors = spec[mode];
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', hexToCssRgb(colors.canvas));

  const payment = page.locator('app-sale-payment-section');
  const upiPill = payment.locator('.payment-mode-pill', { hasText: 'UPI' });
  await expect(upiPill).toHaveAttribute('aria-pressed', 'true');
  expectCloseRgb((await sampleElementColors(upiPill)).borderColor, hexToRgb(colors.primary), 'UPI pill border');
  await expectContrastAtLeast(upiPill, 4.5, `${spec.id} ${mode} UPI pill`);

  const currencyPrefix = payment.locator('.ib-currency-input__symbol').first();
  const mutedRgb = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted'));
  expectCloseRgb(
    (await sampleElementColors(currencyPrefix)).color,
    [mutedRgb[0], mutedRgb[1], mutedRgb[2]],
    'currency prefix ink',
  );
  await expectContrastAtLeast(currencyPrefix, 4.5, `${spec.id} ${mode} currency prefix`);

  const paymentInputs = payment.locator('input[type="number"].ib-currency-input__control');
  await expect(paymentInputs.first()).toHaveValue('100');
  await expect(paymentInputs.nth(1)).toHaveValue('237.5');
  await expect(paymentInputs.first()).toHaveCSS('color', hexToCssRgb(colors.ink));
  await expectContrastAtLeast(paymentInputs.first(), 4.5, `${spec.id} ${mode} paid input`);

  const summary = page.locator('.summary-box');
  await expect(summary).toContainText('Subtotal₹286.02');
  await expect(summary).toContainText('Tax₹51.48');
  await expect(summary).toContainText('Discount-₹37.50');
  await expect(summary).toContainText('Total Due₹337.50');
  await expect(summary).toContainText('Balance Due₹237.50');
  await expectContrastAtLeast(
    summary.locator('.summary-total__amount'),
    4.5,
    `${spec.id} ${mode} summary total`,
  );

  const recordSale = page.getByRole('button', { name: 'Record Sale' });
  await recordSale.scrollIntoViewIfNeeded();
  await expect(recordSale).toHaveCSS('background-color', hexToCssRgb(colors.primary));
  await expect(recordSale).toHaveCSS('color', hexToCssRgb(colors.primaryFg));
  await expectContrastAtLeast(recordSale, 4.5, `${spec.id} ${mode} Record Sale primary button`);
  await expectAxeColorContrastClean(page, '.new-sale-page');
}

async function assertPosInvalidAndDisabledStates(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const verifyCreditBtn = page.locator('.credit-note-verify button');
  await expect(verifyCreditBtn).toBeDisabled();
  await expect(verifyCreditBtn).toHaveCSS('opacity', '0.55');

  const phoneInput = page.locator('app-sale-customer-section input[type="tel"]');
  await phoneInput.fill('bad-phone');
  await phoneInput.blur();
  const errorHint = page.locator('app-sale-customer-section .error-hint');
  await expect(errorHint).toBeVisible();
  await expectContrastAtLeast(errorHint, 4.5, `${spec.id} ${mode} invalid phone message`);
}

async function populateTaxedPosCart(page: Page): Promise<void> {
  await addBatchAt(page, 3, 3);
  await expect(page.locator('.qty-controls app-quantity-field input')).toHaveValue('3');
  const customerName = page.locator('app-sale-customer-section input').first();
  await customerName.fill('Alexandria');
  await page.getByRole('option', { name: /Alexandria Cassandra Long Customer Name/ }).click();
  const payment = page.locator('app-sale-payment-section');
  const upiPill = payment.locator('.payment-mode-pill', { hasText: 'UPI' });
  await upiPill.click();
  await expect(upiPill).toHaveAttribute('aria-pressed', 'true');
  const paymentInputs = payment.locator('input[type="number"].ib-currency-input__control');
  await paymentInputs.first().fill('100');
  await paymentInputs.first().press('Tab');
  await expect(paymentInputs.first()).toHaveValue('100');
  await expect(paymentInputs.nth(1)).toHaveValue('237.5');

  const summary = page.locator('.summary-box');
  await expect(summary).toContainText('Subtotal₹286.02');
  await expect(summary).toContainText('Tax₹51.48');
  await expect(summary).toContainText('Discount-₹37.50');
  await expect(summary).toContainText('Total Due₹337.50');
  await expect(summary).toContainText('Balance Due₹237.50');
}
