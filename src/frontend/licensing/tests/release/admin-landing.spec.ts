import { expect, test, type Browser, type Page } from '@playwright/test';
import { access } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { appearanceTest } from './appearance-profile.fixture';
import { startStaticServer } from './static-server';

const admin = resolve('dist/ADMIN/browser');
const CANONICAL_PALETTES = ['IB-Default', 'Indigo Ink', 'Cobalt', 'Graphite', 'Lagoon'] as const;
const SESSION_PAYLOAD = {
  adminId: 'a3333333-3333-4333-8333-333333333333',
  sessionId: 'a4444444-4444-4444-8444-444444444444',
  capabilities: ['billing', 'support'],
};

interface AuthFixtureController {
  setAuthenticated(value: boolean): void;
}

async function installAdminAuthRoutes(page: Page, initialAuth: boolean): Promise<AuthFixtureController> {
  let authenticated = initialAuth;
  await page.route('**/api/admin/auth/session', (route) => {
    if (!authenticated) {
      return route.fulfill({ status: 401, json: { code: 'AdminAuth.Unauthenticated' } });
    }
    return route.fulfill({
      json: { ...SESSION_PAYLOAD, accessExpiresAt: new Date(Date.now() + 300_000).toISOString() },
    });
  });
  await page.route('**/api/admin/auth/sign-in/context', (route) =>
    route.fulfill({ json: { requestToken: 'release-csrf-token' } }),
  );
  await page.route('**/api/admin/auth/sign-out', (route) => {
    authenticated = false;
    return route.fulfill({ status: 204, body: '' });
  });
  return { setAuthenticated: (value: boolean) => { authenticated = value; } };
}

async function readAppearanceStorage(page: Page) {
  return page.evaluate(() => ({
    mode: localStorage.getItem('intelibill.theme.v1'),
    licensing: localStorage.getItem('intelibill.licensing.palette.v1'),
    merchant: localStorage.getItem('intelibill.merchant.palette.v1'),
  }));
}

async function selectPaletteByKeyboard(
  page: Page,
  combobox: ReturnType<Page['getByRole']>,
  currentName: string,
  targetName: string,
  direction: 'ArrowDown' | 'ArrowUp',
  steps: number,
): Promise<void> {
  await combobox.focus();
  await page.keyboard.press('ArrowDown');
  const listbox = page.locator('.cdk-overlay-container').getByRole('listbox', { name: `Palette: ${currentName}` });
  await expect(listbox).toBeVisible();
  await expect(listbox.getByRole('option', { name: currentName, exact: true }))
    .toHaveAttribute('aria-selected', 'true');
  await expect(listbox.getByRole('option', { name: currentName, exact: true }))
    .toHaveAttribute('data-highlighted', '');
  for (let i = 0; i < steps; i += 1) {
    await page.keyboard.press(direction);
  }
  await expect(listbox.getByRole('option', { name: targetName, exact: true }))
    .toHaveAttribute('data-highlighted', '');
  await page.keyboard.press('Enter');
  await expect(listbox).toHaveCount(0);
}

async function exerciseDesktopPublicAppearance(page: Page, origin: string): Promise<void> {
  await page.goto(origin + '/auth/sign-in');
  await expect(page.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(247, 247, 245)');
  expect(await readAppearanceStorage(page)).toEqual({ mode: null, licensing: null, merchant: null });

  const trigger = page.locator('.adm-auth-topbar').getByRole('button', { name: 'Appearance' });
  await trigger.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' }))
    .toHaveAttribute('aria-pressed', 'true');

  const combobox = dialog.getByRole('combobox', { name: 'Palette: IB-Default' });
  await combobox.focus();
  await page.keyboard.press('ArrowDown');
  const listbox = page.locator('.cdk-overlay-container').getByRole('listbox', { name: 'Palette: IB-Default' });
  await expect(listbox).toBeVisible();
  await expect(listbox.getByRole('option')).toHaveText([...CANONICAL_PALETTES]);
  await expect(listbox.getByRole('option', { name: 'IB-Default', exact: true })).toHaveAttribute('aria-selected', 'true');

  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Escape');
  await expect(listbox).toHaveCount(0);
  await expect(combobox).toBeFocused();
  await expect(combobox).toHaveText('IB-Default');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(trigger).toBeFocused();

  await page.keyboard.press('Enter');
  await expect(dialog).toBeVisible();
  await dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(15, 17, 21)');

  await selectPaletteByKeyboard(page, combobox, 'IB-Default', 'Lagoon', 'ArrowDown', 4);
  await expect(dialog.getByRole('combobox', { name: 'Palette: Lagoon' })).toHaveText('Lagoon');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(12, 32, 36)');
  expect(await readAppearanceStorage(page)).toEqual({ mode: 'dark', licensing: 'lagoon', merchant: null });
  await page.keyboard.press('Escape');
  await expect(trigger).toBeFocused();
}

async function exerciseDesktopConsoleAndSignOut(
  page: Page,
  origin: string,
  auth: AuthFixtureController,
): Promise<void> {
  auth.setAuthenticated(true);
  await page.goto(origin + '/');
  await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(12, 32, 36)');

  const sidebar = page.locator('aside.adm-sidebar--desktop');
  const inlineCombo = sidebar.getByRole('combobox', { name: 'Palette: Lagoon' });
  await expect(inlineCombo).toHaveText('Lagoon');
  await selectPaletteByKeyboard(page, inlineCombo, 'Lagoon', 'Indigo Ink', 'ArrowUp', 3);
  await expect(sidebar.getByRole('combobox', { name: 'Palette: Indigo Ink' })).toHaveText('Indigo Ink');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(26, 27, 41)');

  await sidebar.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Light' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(241, 242, 247)');

  await page.keyboard.press('Alt+Shift+M');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');

  await sidebar.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(sidebar.getByRole('link', { name: 'Finance Attention' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(1440);

  const signOutRequest = page.waitForRequest(
    (req) => req.method() === 'POST' && new URL(req.url()).pathname === '/api/admin/auth/sign-out',
  );
  await page.locator('.adm-topbar').getByRole('button', { name: 'Sign out' }).click();
  await signOutRequest;
  await expect(page).toHaveURL(origin + '/auth/sign-in');
  await expect(page.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(241, 242, 247)');

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(241, 242, 247)');
  expect(await readAppearanceStorage(page)).toEqual({ mode: 'system', licensing: 'indigo-ink', merchant: null });
  await assertPublicPickerState(page, '.adm-auth-topbar', 'Indigo Ink', 'System');
}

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

async function exercisePhoneTouchAppearance(browser: Browser, origin: string): Promise<void> {
  const context = await browser.newContext({
    viewport: { width: 390, height: 844 },
    hasTouch: true,
    isMobile: true,
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
  });
  const page = await context.newPage();
  try {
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
  } finally {
    await context.close();
  }
}

test('admin release requests only its own auth API and sends unauthenticated routes to sign-in', async ({ page }) => {
  await access(join(admin, 'index.html'));
  const server = await startStaticServer(admin);
  try {
    await page.goto(server.origin + '/inventory');
    await expect(page).toHaveURL(server.origin + '/auth/sign-in');
    await expect(page.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Granted capabilities' })).toHaveCount(0);
    await expect(page.getByRole('alert')).toHaveText('Provider sign-in is unavailable. Try again.');
    expect(server.paths.filter((path) => /^\/(api|hubs|ngsw)([\/.-]|$)/.test(path))).toEqual([
      '/api/admin/auth/session',
      '/api/admin/auth/sign-in/context',
    ]);
    expect(await page.evaluate(async () => (await navigator.serviceWorker.getRegistrations()).length)).toBe(0);
  } finally {
    await server.close();
  }
});

async function selectPublicPalette(page: Page, topbarSelector: string, paletteName: string): Promise<void> {
  await page.locator(topbarSelector).getByRole('button', { name: 'Appearance' }).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  const combobox = dialog.getByRole('combobox', { name: /Palette/ });
  await combobox.click();
  const listbox = page.locator('.cdk-overlay-container').getByRole('listbox', { name: /Palette/ });
  await expect(listbox).toBeVisible();
  await listbox.getByRole('option', { name: paletteName, exact: true }).click();
  await expect(combobox).toHaveText(paletteName);
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

async function assertPublicPickerState(
  page: Page,
  topbarSelector: string,
  expectedPalette: string,
  expectedMode: 'System' | 'Light' | 'Dark',
): Promise<void> {
  await page.locator(topbarSelector).getByRole('button', { name: 'Appearance' }).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole('combobox', { name: `Palette: ${expectedPalette}` })).toHaveText(expectedPalette);
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: expectedMode }))
    .toHaveAttribute('aria-pressed', 'true');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

test('operates compact and expanded licensing appearance on desktop and phone', async ({ browser }) => {
  await access(join(admin, 'index.html'));
  const server = await startStaticServer(admin);
  const desktop = await browser.newContext({
    viewport: { width: 1440, height: 900 },
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
  });
  try {
    const page = await desktop.newPage();
    const auth = await installAdminAuthRoutes(page, false);
    await exerciseDesktopPublicAppearance(page, server.origin);
    await exerciseDesktopConsoleAndSignOut(page, server.origin, auth);
    await exercisePhoneTouchAppearance(browser, server.origin);
  } finally {
    await desktop.close();
    await server.close();
  }
});

async function assertSameOriginSelectionsSurviveReload(
  merchantPage: Page,
  licensingPage: Page,
  origin: string,
): Promise<void> {
  await expect(merchantPage.locator('.ib-auth-shell')).toBeVisible();
  await expect(licensingPage.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
  expect(await merchantPage.evaluate(() => location.origin)).toBe(origin);
  expect(await licensingPage.evaluate(() => location.origin)).toBe(origin);
  expect(await readAppearanceStorage(merchantPage)).toEqual({ mode: null, licensing: null, merchant: null });

  await selectPublicPalette(merchantPage, '.ib-auth-topbar__controls', 'Cobalt');
  await expect(merchantPage.locator('html')).toHaveAttribute('data-palette', 'cobalt');
  await expect(merchantPage.locator('.ib-auth-shell')).toHaveCSS('background-color', 'rgb(237, 242, 252)');
  await expect(licensingPage.locator('html')).toHaveAttribute('data-palette', 'ib-default');

  await selectPublicPalette(licensingPage, '.adm-auth-topbar', 'Lagoon');
  await expect(licensingPage.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(licensingPage.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(228, 242, 241)');
  await expect(merchantPage.locator('html')).toHaveAttribute('data-palette', 'cobalt');

  await merchantPage.reload();
  await licensingPage.reload();
  await expect(merchantPage.locator('.ib-auth-shell')).toBeVisible();
  await expect(licensingPage.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
  await expect(merchantPage.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(merchantPage.locator('html')).toHaveAttribute('data-palette', 'cobalt');
  await expect(merchantPage.locator('.ib-auth-shell')).toHaveCSS('background-color', 'rgb(237, 242, 252)');
  await assertPublicPickerState(merchantPage, '.ib-auth-topbar__controls', 'Cobalt', 'System');

  await expect(licensingPage.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(licensingPage.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(licensingPage.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(228, 242, 241)');
  await assertPublicPickerState(licensingPage, '.adm-auth-topbar', 'Lagoon', 'System');
  expect(await readAppearanceStorage(licensingPage)).toEqual({
    mode: null,
    licensing: 'lagoon',
    merchant: 'cobalt',
  });
}

async function assertFreshDarkProfileDefaults(merchantPage: Page, licensingPage: Page): Promise<void> {
  await expect(merchantPage.locator('.ib-auth-shell')).toBeVisible();
  await expect(licensingPage.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();

  for (const [page, shell, topbar] of [
    [merchantPage, '.ib-auth-shell', '.ib-auth-topbar__controls'],
    [licensingPage, '.adm-auth-shell', '.adm-auth-topbar'],
  ] as const) {
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
    await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');
    await expect(page.locator(shell)).toHaveCSS('background-color', 'rgb(15, 17, 21)');
    await assertPublicPickerState(page, topbar, 'IB-Default', 'System');
    expect(await readAppearanceStorage(page)).toEqual({ mode: null, licensing: null, merchant: null });
  }
}

appearanceTest(
  'remembers Merchant Cobalt and licensing Lagoon independently on one origin',
  async ({ browser, appearanceProfile }) => {
    const profileA = await browser.newContext({
      viewport: { width: 1440, height: 900 },
      locale: 'en-IN',
      timezoneId: 'Asia/Kolkata',
      colorScheme: 'light',
      serviceWorkers: 'block',
    });
    const profileB = await browser.newContext({
      viewport: { width: 1440, height: 900 },
      locale: 'en-IN',
      timezoneId: 'Asia/Kolkata',
      colorScheme: 'dark',
      serviceWorkers: 'block',
    });

    try {
      const merchantA = await appearanceProfile.openAppPage(profileA, 'merchant');
      const licensingA = await appearanceProfile.openAppPage(profileA, 'licensing');
      await assertSameOriginSelectionsSurviveReload(merchantA, licensingA, appearanceProfile.origin);

      const merchantB = await appearanceProfile.openAppPage(profileB, 'merchant');
      const licensingB = await appearanceProfile.openAppPage(profileB, 'licensing');
      await assertFreshDarkProfileDefaults(merchantB, licensingB);

      await merchantA.reload();
      await licensingA.reload();
      await expect(merchantA.locator('.ib-auth-shell')).toBeVisible();
      await expect(licensingA.getByRole('heading', { name: 'Sign in to the Provider Console' })).toBeVisible();
      await expect(merchantA.locator('html')).toHaveAttribute('data-palette', 'cobalt');
      await expect(licensingA.locator('html')).toHaveAttribute('data-palette', 'lagoon');
    } finally {
      await profileB.close();
      await profileA.close();
    }
  },
);
