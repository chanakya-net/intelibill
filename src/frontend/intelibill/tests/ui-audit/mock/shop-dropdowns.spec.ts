import { expect, test, type Page } from '@playwright/test';

import { createDashboardScenario, installDashboardFixture } from '../fixtures/dashboard.fixture';
import { waitForStablePage } from '../support/audit-page';

test.describe('shop dropdowns', () => {
  test.beforeEach(async ({ page }) => {
    await installDashboardFixture(page, createDashboardScenario());
    await page.clock.setFixedTime(new Date('2026-07-29T09:30:00+05:30'));
    await page.goto('/dashboard');
    await waitForStablePage(page);
  });

  test('selects GST state, registration and e-invoicing in Add Shop two-step dialog', async ({
    page,
  }) => {
    await openShopAction(page, 'Add Shop');
    const dialog = page.locator('.cdk-overlay-pane.create-shop-dialog .ib-modal');

    await dialog.locator('#shop-name').fill('Dropdown Test Shop');
    await dialog.locator('#shop-address').fill('123 Test Road');
    await dialog.locator('#shop-city').fill('Bengaluru');
    await dialog.locator('#shop-state').fill('Karnataka');
    await dialog.locator('#shop-pincode').fill('560001');
    await dialog.getByTestId('create-continue-tax').click();

    const stateSelect = dialog.locator('select[formcontrolname="stateCode"]');
    await expect(stateSelect.locator('option:checked')).toHaveText('Karnataka (29)');

    await dialog.locator('[data-regime="Regular"]').click();
    const eInvoiceSelect = dialog.locator('select[formcontrolname="eInvoiceStatus"]');
    await eInvoiceSelect.selectOption({ label: 'Exempt from e-invoicing' });
    await expect(eInvoiceSelect.locator('option:checked')).toHaveText('Exempt from e-invoicing');

    await dialog.locator('[data-regime="Unregistered"]').click();
    await expect(dialog.locator('select[formcontrolname="eInvoiceStatus"]')).toHaveCount(0);

    // Refuse the mocked write after observing the payload; no real shop is created.
    await page.route('http://localhost:5277/api/shops', (route) =>
      route.fulfill({
        status: 422,
        json: { title: 'UiAudit.DeclaredShopError' },
      }),
    );
    const submitted = page.waitForRequest(
      (request) =>
        request.method() === 'POST' && request.url() === 'http://localhost:5277/api/shops',
    );
    await dialog.locator('button[type="submit"]').click();
    expect((await submitted).postDataJSON().taxProfile).toMatchObject({
      stateCode: '29',
      taxRegime: 'Unregistered',
      eInvoiceStatus: null,
    });
  });

  test('selects GST options and bank account type in dedicated Shop Settings page', async ({
    page,
  }) => {
    await openShopAction(page, 'Manage Shop');
    await expect(page).toHaveURL(/\/shops\/settings/);

    await page.getByTestId('shop-tab-tax').click();
    const form = page.locator('app-shop-tax-profile-form');
    const stateSelect = form.locator('select[formcontrolname="stateCode"]');
    await stateSelect.selectOption({ label: 'Delhi (07)' });
    await expect(stateSelect.locator('option:checked')).toHaveText('Delhi (07)');
    await form.locator('[data-regime="Regular"]').click();
    const eInvoice = form.locator('select#tax-profile-einvoice-input');
    await expect(eInvoice).toBeVisible();
    await eInvoice.selectOption({ index: 1 });
    await expect(eInvoice.locator('option:checked')).toHaveText(
      'Turnover is below the e-invoicing limit',
    );

    await page.getByTestId('shop-tab-bank').click();
    const accountTypeSelect = page.locator('select[formcontrolname="accountType"]');
    await accountTypeSelect.selectOption({ label: 'Savings' });
    await expect(accountTypeSelect.locator('option:checked')).toHaveText('Savings');
  });
});

async function openShopAction(page: Page, label: 'Add Shop' | 'Manage Shop'): Promise<void> {
  const mobileTrigger = page.locator('.mobile-menu-trigger');
  if (await mobileTrigger.isVisible()) {
    await mobileTrigger.click();
    await page.locator('.mobile-nav-drawer').getByRole('button', { name: label, exact: true }).click();
    return;
  }
  await page.locator('.shell-sidebar .ib-profile__trigger').click();
  await page
    .locator('.shell-sidebar .ib-profile__popover')
    .getByRole('menuitem', { name: label, exact: true })
    .click();
}
