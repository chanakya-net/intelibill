import { requiredValue } from '../../helpers/required-value';
import { expect, test, type Locator, type Page } from '@playwright/test';

import { waitForStablePage } from '../support/audit-page';
import { createInventoryScenario, installInventoryFixture } from '../fixtures/inventory.fixture';

const HSN_LOOKUP_URL = 'http://localhost:5277/api/hsn/lookup';
const RICE_SUGGESTIONS = [
  { hsnCode: '10063020', gstRate: 5 },
  { hsnCode: '10063020', gstRate: 0 },
  { hsnCode: '10063090', gstRate: 0.25 },
];

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('inventory-hsn-suggestions', () => {
  test('picks an HSN and GST rate pair from the popup with the keyboard', async ({ page }) => {
    const dialog = await openAddDialogWithSuggestions(page, RICE_SUGGESTIONS);
    const popup = await lookUp(page, 'Basmati rice');

    await expect(page.locator('#add-product-hsn')).toBeFocused();
    await expect(popup.getByRole('option')).toHaveText([
      '10063020 · GST 5%',
      '10063020 · GST 0%',
      '10063090 · GST 0.25%',
    ]);
    const firstOptionId = await popup.getByRole('option').first().getAttribute('id');
    await expect(page.locator('#add-product-hsn')).toHaveAttribute('aria-activedescendant', requiredValue(firstOptionId));
    await expect(popup.getByRole('option').first()).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('#add-product-hsn')).toHaveValue('');
    await expectPopupUnderField(page, popup);

    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await expect(popup.getByRole('option').nth(2)).toHaveAttribute('aria-selected', 'true');
    await page.keyboard.press('Enter');

    await expect(popup).toHaveCount(0);
    await expect(page.locator('#add-product-hsn')).toHaveValue('10063090');
    await expect(page.locator('#add-product-tax')).toHaveValue('0.25');
    await expect(dialog).toBeVisible();
    await expect(dialog.locator(':focus')).toHaveCount(1);
  });

  test('closes the popup on Escape without changing the form or closing the dialog', async ({
    page,
  }) => {
    const dialog = await openAddDialogWithSuggestions(page, RICE_SUGGESTIONS);
    await page.locator('#add-product-hsn').fill('1006');
    const popup = await lookUp(page, 'Basmati rice');

    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Escape');

    await expect(popup).toHaveCount(0);
    await expect(dialog).toBeVisible();
    await expect(page.locator('#add-product-hsn')).toHaveValue('1006');
    await expect(page.locator('#add-product-tax')).toHaveValue('0');
    await expect(dialog.locator(':focus')).toHaveCount(1);
  });

  test('tabs out of HSN to tax while suggestions are open', async ({ page }) => {
    await openAddDialogWithSuggestions(page, RICE_SUGGESTIONS);
    const popup = await lookUp(page, 'Basmati rice');
    await page.keyboard.press('Tab');
    await expect(page.locator('#add-product-tax')).toBeFocused();
    await expect(popup).toHaveCount(0);
  });

  test('selects a pair on click and fills a single result without a popup', async ({ page }) => {
    await openAddDialogWithSuggestions(page, RICE_SUGGESTIONS);
    const popup = await lookUp(page, 'Basmati rice');

    await popup.getByRole('option').nth(1).click();

    await expect(popup).toHaveCount(0);
    await expect(page.locator('#add-product-hsn')).toHaveValue('10063020');
    await expect(page.locator('#add-product-tax')).toHaveValue('0');

    await page.unroute(HSN_LOOKUP_URL);
    await routeHsnLookup(page, [{ hsnCode: '84713010', gstRate: 18 }]);
    const lookup = page.waitForResponse(HSN_LOOKUP_URL);
    await page.locator('#add-product-name').fill('Laptop');
    await page.locator('#add-product-name').blur();
    await lookup;

    await expect(page.locator('#add-product-hsn')).toHaveValue('84713010');
    await expect(page.locator('#add-product-tax')).toHaveValue('18');
    await expect(suggestionPopup(page)).toHaveCount(0);
  });

  test('leaves the form alone when the lookup finds nothing', async ({ page }) => {
    await openAddDialogWithSuggestions(page, []);
    await page.locator('#add-product-hsn').fill('1006');
    const lookup = page.waitForResponse(HSN_LOOKUP_URL);
    await page.locator('#add-product-name').fill('asdfgh');
    await page.locator('#add-product-name').blur();
    await lookup;

    await expect(suggestionPopup(page)).toHaveCount(0);
    await expect(page.locator('#add-product-hsn')).toHaveValue('1006');
    await expect(page.locator('#add-product-tax')).toHaveValue('0');
  });
});

/** The popup hangs directly below the HSN field and stays inside the viewport, also in a scrolled dialog. */
async function expectPopupUnderField(page: Page, popup: Locator): Promise<void> {
  const field = requiredValue((await page.locator('#add-product-hsn').boundingBox()));
  const box = requiredValue((await popup.boundingBox()));
  const viewport = requiredValue(page.viewportSize());

  expect(Math.abs(box.x - field.x)).toBeLessThanOrEqual(1);
  expect(box.y).toBeGreaterThanOrEqual(field.y + field.height);
  expect(box.y - (field.y + field.height)).toBeLessThanOrEqual(8);
  expect(box.y + box.height).toBeLessThanOrEqual(viewport.height);
}

function suggestionPopup(page: Page): Locator {
  return page.locator('[role="listbox"][id^="hsn-suggestion-list-"]');
}

async function routeHsnLookup(
  page: Page,
  suggestions: readonly { hsnCode: string; gstRate: number }[],
): Promise<void> {
  await page.route(HSN_LOOKUP_URL, (route) =>
    route.fulfill({ contentType: 'application/json', body: JSON.stringify({ suggestions }) }),
  );
}

async function openAddDialogWithSuggestions(
  page: Page,
  suggestions: readonly { hsnCode: string; gstRate: number }[],
): Promise<Locator> {
  await installInventoryFixture(page, createInventoryScenario());
  await routeHsnLookup(page, suggestions);
  await page.goto('/inventory');
  await waitForStablePage(page);
  await page.locator('.inventory-header__actions button.ib-btn--primary').click();
  const dialog = page.locator('.cdk-overlay-pane.add-product-dialog .ib-modal:visible');
  await expect(dialog).toBeVisible();
  return dialog;
}

/** Tab through the product form after the name lookup returns. */
async function lookUp(page: Page, productName: string): Promise<Locator> {
  const response = page.waitForResponse(HSN_LOOKUP_URL);
  await page.locator('#add-product-name').fill(productName);
  await page.keyboard.press('Tab');
  await response;
  const popup = suggestionPopup(page);
  await expect(page.locator('app-inventory-barcode-field input')).toBeFocused();
  await expect(popup).toHaveCount(0);
  await page.locator('#add-product-scale').press('Tab');
  await expect(popup).toBeVisible();
  return popup;
}
