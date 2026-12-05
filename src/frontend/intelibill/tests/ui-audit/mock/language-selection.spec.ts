import { expect, test } from '@playwright/test';

import { createShellScenario, installShellFixture } from '../fixtures/shell.fixture';
import { waitForStablePage } from '../support/audit-page';

test('shows the restored language when the navigation menu opens after refresh', async ({ page }, testInfo) => {
  await installShellFixture(page, createShellScenario({ role: 'Owner', locale: 'hi-IN' }));
  await page.goto('/sales');
  await waitForStablePage(page);
  await page.reload();
  await waitForStablePage(page);

  const mobile = testInfo.project.name === 'chromium-mobile';
  await page.locator(mobile ? '.mobile-menu-trigger' : '.shell-sidebar .ib-profile__trigger').click();
  const select = page.locator(mobile ? '.mobile-nav-drawer select' : '#ib-sidebar-lang-select');
  await expect(select).toHaveValue('hi-IN');
  await select.selectOption('en-IN');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-IN');
  await expect(page.locator(mobile ? '.mobile-nav-drawer' : '.ib-profile__popover')).toContainText('Palette');
  await expect(select).toHaveValue('en-IN');
});

test('switches from English to Hindi', async ({ page }, testInfo) => {
  await installShellFixture(page, createShellScenario({ role: 'Owner', locale: 'en-IN' }));
  await page.goto('/sales');
  await waitForStablePage(page);
  const mobile = testInfo.project.name === 'chromium-mobile';
  await page.locator(mobile ? '.mobile-menu-trigger' : '.shell-sidebar .ib-profile__trigger').click();
  const select = page.locator(mobile ? '.mobile-nav-drawer select' : '#ib-sidebar-lang-select');
  await select.selectOption('hi-IN');
  await expect(page.locator('html')).toHaveAttribute('lang', 'hi-IN');
  await expect(select).toHaveValue('hi-IN');
});
