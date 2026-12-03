import { expect, test as base, type Page } from '@playwright/test';
import { resolve } from 'node:path';
import { CANONICAL_PALETTES, installAdminAuthRoutes, readAppearanceStorage } from './appearance-controls.fixture';
import { startStaticServer } from './static-server';

const test = base.extend<{ origin: string }>({
  origin: async ({}, use) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    try {
      await use(server.origin);
    } finally {
      await server.close();
    }
  },
});

test.use({
  viewport: { width: 390, height: 844 },
  hasTouch: true,
  isMobile: true,
  colorScheme: 'light',
});

test('keeps the palette selected by touch after reloading phone sign-in', async ({ page, origin }) => {
  await installAdminAuthRoutes(page, false);
  await page.goto(origin + '/auth/sign-in');
  const signInHeading = page.getByRole('heading', { name: 'Sign in to the Provider Console' });
  await expect(signInHeading).toBeVisible();

  const trigger = page.locator('.adm-auth-topbar').getByRole('button', { name: 'Appearance' });
  await trigger.tap();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' }))
    .toHaveAttribute('aria-pressed', 'true');
  await dialog.getByRole('combobox', { name: 'Palette: IB-Default' }).tap();

  const listbox = page.getByRole('listbox', { name: 'Palette: IB-Default' });
  await expect(listbox.getByRole('option')).toHaveText([...CANONICAL_PALETTES]);
  await expect(listbox.getByRole('option', { name: 'IB-Default', exact: true })).toHaveAttribute('aria-selected', 'true');
  await listbox.getByRole('option', { name: 'Graphite', exact: true }).tap();
  await expect(dialog.getByRole('combobox', { name: 'Palette: Graphite' })).toHaveText('Graphite');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'graphite');

  await page.reload();
  await expect(signInHeading).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'graphite');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(234, 236, 239)');
  await trigger.tap();
  await expect(dialog.getByRole('combobox', { name: 'Palette: Graphite' })).toHaveText('Graphite');
  expect(await readAppearanceStorage(page)).toEqual({ mode: null, licensing: 'graphite', merchant: null });
});

async function exercisePhoneSheetInlineAppearance(page: Page): Promise<void> {
  const menuToggle = page.getByRole('button', { name: 'Open navigation' });
  await menuToggle.tap();
  const sheet = page.locator('aside.adm-mobile-sheet');
  await expect(sheet).toBeVisible();
  await expect(sheet.getByRole('link', { name: 'Finance Attention' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);

  await sheet.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Light' }).tap();
  const sheetCombo = sheet.getByRole('combobox', { name: 'Palette: Cobalt' });
  await sheetCombo.tap();
  const sheetList = page.locator('.cdk-overlay-container').getByRole('listbox', { name: 'Palette: Cobalt' });
  await expect(sheetList.getByRole('option', { name: 'Cobalt', exact: true })).toHaveAttribute('aria-selected', 'true');
  await sheetList.getByRole('option', { name: 'Lagoon', exact: true }).tap();
  await expect(sheet.getByRole('combobox', { name: 'Palette: Lagoon' })).toHaveText('Lagoon');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(228, 242, 241)');

  await sheet.getByRole('combobox', { name: 'Palette: Lagoon' }).tap();
  await page.keyboard.press('Escape');
  await expect(page.locator('.cdk-overlay-container').getByRole('listbox')).toHaveCount(0);
  await expect(sheet.getByRole('combobox', { name: 'Palette: Lagoon' })).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(sheet).toHaveCount(0);
  await expect(menuToggle).toBeFocused();
}

test('operates compact and expanded licensing appearance by touch in the phone console', async ({ page, origin }) => {
  await installAdminAuthRoutes(page, true);
  await page.goto(origin + '/');
  await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');

  await page.locator('.adm-topbar').getByRole('button', { name: 'Appearance' }).tap();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' }).tap();
  await dialog.getByRole('combobox', { name: 'Palette: IB-Default' }).tap();
  const compactList = page.locator('.cdk-overlay-container').getByRole('listbox', { name: 'Palette: IB-Default' });
  await expect(compactList.getByRole('option')).toHaveText([...CANONICAL_PALETTES]);
  await compactList.getByRole('option', { name: 'Cobalt', exact: true }).tap();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'cobalt');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(16, 25, 43)');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);

  await exercisePhoneSheetInlineAppearance(page);

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  expect(await readAppearanceStorage(page)).toEqual({ mode: 'light', licensing: 'lagoon', merchant: null });
});
