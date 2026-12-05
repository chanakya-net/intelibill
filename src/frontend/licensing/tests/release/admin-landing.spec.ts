import { expect, test, type Page } from '@playwright/test';
import { access } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import {
  exerciseFailedThemeWrites,
  exerciseFirstPaint,
  fallbackThemeCases,
  savedThemeCases,
  storageDeniedCase,
  type ThemeEntry,
} from '../../../intelibill/tests/ui-audit/release/theme-first-paint.fixture';
import {
  CANONICAL_PALETTES,
  installAdminAuthRoutes,
  readAppearanceStorage,
  type AuthFixtureController,
} from './appearance-controls.fixture';
import { appearanceTest } from './appearance-profile.fixture';
import { startStaticServer } from './static-server';
import { assertConsolePalette, PALETTE_MODE_MATRIX, seedPalette } from './palette-matrix.fixture';
import { expectContrastAtLeast, hexToCssRgb } from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';

const admin = resolve('dist/ADMIN/browser');

async function selectPaletteByKeyboard(
  page: Page,
  container: ReturnType<Page['locator']>,
  currentName: string,
  targetName: string,
  direction: 'ArrowRight' | 'ArrowLeft',
  steps: number,
): Promise<void> {
  const paletteGroup = container.getByRole('group', { name: 'Palette' });
  const currentSwatch = paletteGroup.getByRole('button', { name: currentName, exact: true });
  await expect(currentSwatch).toHaveAttribute('aria-pressed', 'true');
  await currentSwatch.focus();
  for (let i = 0; i < steps; i += 1) {
    await page.keyboard.press(direction);
  }
  const targetSwatch = paletteGroup.getByRole('button', { name: targetName, exact: true });
  await expect(targetSwatch).toBeFocused();
  await expect(targetSwatch).toHaveAttribute('aria-pressed', 'true');
  await expect(container.locator('.ib-theme-field__value')).toHaveText(targetName);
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

  const paletteGroup = dialog.getByRole('group', { name: 'Palette' });
  const swatches = paletteGroup.getByRole('button');
  await expect(swatches).toHaveCount(CANONICAL_PALETTES.length);
  for (const [index, name] of CANONICAL_PALETTES.entries()) {
    await expect(swatches.nth(index)).toHaveAttribute('aria-label', name);
  }
  await expect(swatches.nth(0)).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText('IB-Default');

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(trigger).toBeFocused();

  await page.keyboard.press('Enter');
  await expect(dialog).toBeVisible();
  await dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(15, 17, 21)');

  await selectPaletteByKeyboard(page, dialog, 'IB-Default', 'Lagoon', 'ArrowRight', 4);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(page.locator('.adm-auth-shell')).toHaveCSS('background-color', 'rgb(12, 32, 36)');
  expect(await readAppearanceStorage(page)).toEqual({ mode: 'dark', licensing: 'lagoon', merchant: null });
  await page.keyboard.press('Escape');
  await expect(trigger).toBeFocused();
}

async function checkDesktopCompactAppearance(page: Page, selectedPalette: string): Promise<void> {
  const trigger = page.locator('.adm-topbar').getByRole('button', { name: 'Appearance' });
  await trigger.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(selectedPalette);
  await expect(
    dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: selectedPalette, exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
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
  const profileTrigger = sidebar.getByTestId('sidebar-profile-trigger');
  const profilePopover = page.getByTestId('sidebar-profile-popover');
  await profileTrigger.click();
  await expect(profilePopover).toBeVisible();
  await expect(profilePopover.locator('.ib-theme-field__value')).toHaveText('Lagoon');
  await selectPaletteByKeyboard(page, profilePopover, 'Lagoon', 'Indigo Ink', 'ArrowLeft', 3);
  await page.keyboard.press('Escape');
  await expect(profilePopover).toHaveCount(0);
  await checkDesktopCompactAppearance(page, 'Indigo Ink');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(26, 27, 41)');

  await profileTrigger.click();
  await expect(profilePopover).toBeVisible();
  await profilePopover.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Light' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', 'rgb(241, 242, 247)');

  await page.keyboard.press('Alt+Shift+M');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');

  await profilePopover.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await page.keyboard.press('Escape');
  await expect(profilePopover).toHaveCount(0);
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
  const swatch = dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: paletteName, exact: true });
  await swatch.click();
  await expect(swatch).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(paletteName);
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
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(expectedPalette);
  await expect(
    dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: expectedPalette, exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: expectedMode }))
    .toHaveAttribute('aria-pressed', 'true');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

test('operates compact and expanded licensing appearance on desktop', async ({ browser }) => {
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

const licensingEntry: ThemeEntry = {
  app: 'licensing',
  path: '/auth/sign-in',
  root: 'adm-root',
  shell: '.adm-auth-shell',
  setup: (page) => installAdminAuthRoutes(page, false),
};

test.describe('production theme @first-paint', () => {
  const scenarios = [
    ...savedThemeCases.map((scenario) => [`restores the Provider Console canvas independently (${scenario.name})`, scenario] as const),
    ...fallbackThemeCases.map((scenario) => [`resolves each appearance key independently (${scenario.name})`, scenario] as const),
    ['renders the sign-in form with localStorage denied', storageDeniedCase] as const,
  ];

  for (const [title, scenario] of scenarios) {
    test(title, async ({ browser }) => {
      const server = await startStaticServer(admin);
      try {
        await exerciseFirstPaint(browser, server.origin, licensingEntry, scenario);
      } finally {
        await server.close();
      }
    });
  }

  test('keeps the new palette on this page after a write failure', async ({ browser }) => {
    const server = await startStaticServer(admin);
    try {
      await exerciseFailedThemeWrites(browser, server.origin, licensingEntry);
    } finally {
      await server.close();
    }
  });
});

for (const width of [1440, 390]) {
  for (const { spec, mode } of PALETTE_MODE_MATRIX) {
    test(`overview palette ${spec.id} ${mode} at ${width}px`, async ({ page }) => {
      const server = await startStaticServer(admin);
      try {
        await page.setViewportSize({ width, height: 900 });
        await seedPalette(page, spec.id, mode);
        await installAdminAuthRoutes(page, true);
        await page.goto(server.origin + '/');
        await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
        await expect(page.getByRole('heading', { name: 'Start here' })).toBeVisible();
        await expect(page.getByRole('tab', { name: /My Access & Grants/ })).toBeVisible();
        await assertConsolePalette(page, spec, mode);
        await expect(page.locator('.adm-split-pane').first()).toHaveCSS('background-color',
          hexToCssRgb(spec[mode].surface));
        expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      } finally {
        await server.close();
      }
    });
  }
}

test('session details remain readable on Lagoon secondary surfaces', async ({ page }) => {
  const server = await startStaticServer(admin);
  try {
    await seedPalette(page, 'lagoon', 'light');
    await installAdminAuthRoutes(page, true);
    await page.route('**/api/admin/sessions', route => route.fulfill({ json: {
      items: [{
        id: 'a4444444-4444-4444-8444-444444444444', isCurrent: true,
        createdAt: '2026-01-01T00:00:00Z', lastSeenAt: '2026-01-01T00:00:00Z',
        absoluteExpiresAt: '2027-01-01T00:00:00Z',
      }], nextCursor: null,
    } }));
    await page.goto(server.origin + '/security/sessions');
    const label = page.getByText('Signed in', { exact: true });
    await expect(label).toBeVisible();
    await expectContrastAtLeast(label, 4.5, 'session detail label');
  } finally {
    await server.close();
  }
});

for (const width of [1440, 390]) {
  test(`open language overlay follows palette changes at ${width}px`, async ({ page, context }) => {
    const server = await startStaticServer(admin);
    try {
      await page.setViewportSize({ width, height: 900 });
      await seedPalette(page, 'ib-default', 'dark');
      await installAdminAuthRoutes(page, true);
      await page.goto(server.origin + '/');
      await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
      await page.getByTestId('console-language').click();
      const menu = page.locator('.adm-lang-popover');
      await expect(menu).toBeVisible();
      await expect(menu).toHaveCSS('background-color', 'rgb(22, 25, 31)');
      await menu.evaluate(element => element.setAttribute('data-palette-probe', 'still-open'));
      const sibling = await context.newPage();
      try {
        await sibling.goto(server.origin + '/auth/sign-in');
        await sibling.evaluate(() => localStorage.setItem('intelibill.licensing.palette.v1', 'cobalt'));
        await expect(page.locator('html')).toHaveAttribute('data-palette', 'cobalt');
        await expect(menu).toHaveAttribute('data-palette-probe', 'still-open');
        await expect(menu).toHaveCSS('background-color', 'rgb(24, 34, 57)');
        const selected = menu.locator('.adm-lang-option.is-active');
        await selected.evaluate(async element => {
          await Promise.all(element.getAnimations().map(animation => animation.finished));
        });
        await expectContrastAtLeast(selected, 4.5, 'selected language');
      } finally {
        await sibling.close();
      }
      await page.keyboard.press('Escape');
      await expect(menu).toHaveCount(0);
      await expect(page.getByTestId('console-language')).toBeFocused();
    } finally {
      await server.close();
    }
  });
}
