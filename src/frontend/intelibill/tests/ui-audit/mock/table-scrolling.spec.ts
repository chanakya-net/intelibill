import { expect, test, type Locator } from '@playwright/test';

import {
  createInventoryScenario,
  DENSE_INVENTORY_ITEMS,
  installInventoryFixture,
} from '../fixtures/inventory.fixture';

function top(locator: Locator): Promise<number> {
  return locator.evaluate((element) => Math.round(element.getBoundingClientRect().top));
}

test('scrolls the inventory records while the title and pagination stay in place', async ({ page }) => {
  await installInventoryFixture(page, createInventoryScenario({ items: DENSE_INVENTORY_ITEMS }));
  await page.goto('/inventory');

  const table = page.locator('app-inventory-table');
  const records = table.locator('.ib-table-wrap:visible table, .product-list:visible');
  const title = page.getByRole('heading', { level: 1 });
  const pagination = table.locator('ib-pagination:visible');
  const viewport = table.locator('.ib-table-viewport:visible');
  await expect(records).toBeVisible();
  await expect(pagination).toBeInViewport();
  const titleTop = await top(title);
  const paginationTop = await top(pagination);
  const columnHeading = records.locator('thead th').first();
  const columnTop = (await columnHeading.count()) ? await top(columnHeading) : null;

  await viewport.hover({ position: { x: 40, y: 25 } });
  await page.mouse.wheel(0, 280);

  await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
  expect(await top(title)).toBe(titleTop);
  expect(await top(pagination)).toBe(paginationTop);
  if (columnTop !== null) {
    expect(await top(columnHeading)).toBe(columnTop);
  }
});

test('keeps records and pagination reachable in a short window', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 520 });
  await installInventoryFixture(page, createInventoryScenario({ items: DENSE_INVENTORY_ITEMS }));
  await page.goto('/inventory');

  const viewport = page.locator('app-inventory-table .ib-table-viewport:visible');
  await expect(viewport).toBeVisible();
  expect(await viewport.evaluate((element) => element.scrollHeight - element.clientHeight)).toBeGreaterThan(0);
  await page.locator('app-inventory-table ib-pagination:visible button').last().click();
  await expect(page.locator('app-inventory-table ib-pagination:visible')).toContainText('21');
});
