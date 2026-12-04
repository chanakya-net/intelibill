import { expect, test } from '@playwright/test';

import { mockExternalRequests } from '../support/audit-page';

const previews = [
  '/sales/sale-audit/print',
  '/sales/credit-notes/CN-001/print',
  '/inventory/purchase-orders/po-audit/print',
];

for (const preview of previews) {
  test(`Close returns from ${preview} to the originating tab screen`, async ({ page }) => {
    await mockExternalRequests(page, { authenticated: true });
    await page.goto('/sales');
    await expect(page.locator('.sales-ledger-page')).toBeVisible();
    await page.goto(preview);
    await page.getByRole('button', { name: 'Close', exact: true }).click();
    await expect(page).toHaveURL(/\/sales$/);
    await expect(page.locator('.sales-ledger-page')).toBeVisible();
  });
}
