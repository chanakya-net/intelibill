import { expect, test } from '@playwright/test';
import { createDashboardScenario, installDashboardFixture } from '../fixtures/dashboard.fixture';

test.describe('GST Returns registration capability', () => {
  for (const eligible of [false, true]) {
    test(`gates navigation and direct route when eligibility is ${eligible}`, async ({ page }) => {
      const base = createDashboardScenario();
      const original = base.shell.shopDetails['shop-primary'];
      const scenario = { ...base, shell: { ...base.shell, shopDetails: {
        ...base.shell.shopDetails,
        'shop-primary': { ...original, canUseGstReturns: eligible },
      } } };
      await installDashboardFixture(page, scenario);
      await page.clock.setFixedTime(new Date('2026-07-29T09:30:00+05:30'));
      await page.goto('/dashboard');
      await expect(page.locator('app-shell')).toBeVisible();
      const mobile = page.locator('.mobile-menu-trigger');
      const isMobile = await mobile.isVisible();
      if (isMobile) await mobile.click();
      const navigation = isMobile ? page.locator('.mobile-nav-drawer') : page.locator('.shell-sidebar');
      await navigation.locator('[data-nav-group="finance"]').click();
      await expect(navigation.locator('a[href="/reports/gst"]')).toHaveCount(eligible ? 1 : 0);
      await page.goto('/reports/gst/gstr2b');
      if (eligible) await expect(page).toHaveURL(/\/reports\/gst\/gstr2b/);
      else await expect(page).toHaveURL(/\/dashboard/);
      await page.goto('/shops/settings');
      await expect(page.getByTestId('shop-tab-tax')).toBeVisible();
    });
  }
});
