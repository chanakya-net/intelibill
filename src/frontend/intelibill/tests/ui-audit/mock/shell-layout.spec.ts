import { chromium, expect, firefox, test, webkit, type BrowserType, type Page } from '@playwright/test';

import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures, mockExternalRequests, waitForStablePage } from '../support/audit-page';
import {
  SHELL_ENGLISH_VIEWPORTS,
  SHELL_LOCALE_VIEWPORTS,
  createShellScenario,
  filterDeclaredShellFailures,
  installShellFixture,
  installShellRoutes,
  type ShellScenario,
} from '../fixtures/shell.fixture';
import {
  APPROVED_PALETTES,
  STATUS_HEX,
  assertRenderedPalette,
  expectAxeColorContrastClean,
  expectContrastAtLeast,
  hexToCssRgb,
  switchPaletteViaSiblingTab,
} from '../fixtures/palette-audit.helper';

const API_BASE = 'http://localhost:5277/api';
const ROLE_PROFILES = [
  { role: 'Owner', offlineEnabled: true, profileLabels: ['Add Shop', 'Manage Shop'], absentLabels: [] },
  { role: 'Manager', offlineEnabled: false, profileLabels: ['Manage Shop'], absentLabels: ['Add Shop'] },
  { role: 'Staff', offlineEnabled: false, profileLabels: [], absentLabels: ['Add Shop', 'Manage Shop'] },
] as const;
const OVERLAYS = [
  { actionIndex: 3, root: '.cdk-overlay-pane.create-shop-dialog .ib-modal' },
  { actionIndex: 2, root: '.cdk-overlay-pane.change-password-dialog .ib-modal' },
] as const;
type OverlayForm = 'create' | 'password';

test.describe('shell', () => {
  test('loads deterministic shell fixtures and rejects undeclared failures', async ({ page }) => {
    const scenario = createShellScenario({ role: 'Owner' });
    const collector = collectBrowserFailures(page);

    try {
      await installShellFixture(page, scenario);
      await page.goto('/sales');
      await waitForStablePage(page);

      await expect(page.locator('.app-shell')).toBeVisible();
      await expect(page.locator('.active-shop-caption').first()).toContainText(scenario.shops[0].shopName);
      const declared = { method: 'POST', url: `${API_BASE}/users/me/change-password`, status: 422 } as const;
      const failures = filterDeclaredShellFailures(
        [
          { kind: 'response', message: 'HTTP 422', url: declared.url, method: declared.method },
          { kind: 'response', message: 'HTTP 500', url: declared.url, method: declared.method },
          { kind: 'response', message: 'HTTP 422', url: declared.url, method: 'GET' },
          { kind: 'response', message: 'HTTP 422', url: `${API_BASE}/shops`, method: declared.method },
        ],
        [declared],
      );

      expect(failures).toHaveLength(3);
      expect(failures).toEqual(expect.arrayContaining([
        expect.objectContaining({ message: 'HTTP 500' }),
        expect.objectContaining({ method: 'GET' }),
        expect.objectContaining({ url: `${API_BASE}/shops` }),
      ]));
      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
    }
  });

  test('keeps responsive navigation and long labels inside every English viewport', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual scoped browser matrix');
    test.setTimeout(180_000);

    for (const browserType of [chromium, firefox, webkit]) {
      for (const viewport of SHELL_ENGLISH_VIEWPORTS) {
        await withShellPage(
          browserType,
          { width: viewport.width, height: viewport.height },
          createShellScenario({ role: 'Owner', longLabels: true }),
          (page) => assertResponsiveShell(page, viewport.width),
        );
      }
    }

    for (const locale of SUPPORTED_LANGUAGES) {
      for (const viewport of SHELL_LOCALE_VIEWPORTS) {
        await withShellPage(
          chromium,
          { width: viewport.width, height: viewport.height },
          createShellScenario({ locale, longLabels: true }),
          (page) => assertResponsiveShell(page, viewport.width),
        );
      }
    }
  });

  test('renders role-aware shop, profile, and feature controls', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'representative role profiles');
    test.setTimeout(90_000);

    for (const profile of ROLE_PROFILES) {
      await withShellPage(
        chromium,
        { width: 1440, height: 900 },
        createShellScenario({ role: profile.role, offlineEnabled: profile.offlineEnabled, longLabels: true }),
        (page) => assertRoleControls(page, profile),
      );
    }

    await withShellPage(
      chromium,
      { width: 360, height: 800 },
      createShellScenario({ role: 'Owner', offlineEnabled: false, apiStates: { offlineSnapshot: 'loading' } }),
      async (page) => {
        const toggle = page.locator('.offline-sales-toggle');
        await toggle.click();
        await expect(toggle).toHaveClass(/is-pending/);
        await expect(toggle).toBeDisabled();
      },
    );
  });

  test('keeps header menu and shortcuts triggers within tablet and desktop viewports', async ({
    page,
  }) => {
    for (const longLabels of [false, true]) {
      const scenario = createShellScenario({ role: 'Owner', longLabels });
      const collector = collectBrowserFailures(page);
      try {
        await page.unrouteAll({ behavior: 'ignoreErrors' });
        await installShellFixture(page, scenario);
        await page.goto('/sales');
        await waitForStablePage(page);

        for (const width of [768, 820, 900, 1024]) {
          await page.setViewportSize({ width, height: 900 });
          const target =
            width <= 960
              ? page.locator('.mobile-menu-trigger')
              : page.locator('.shell-shortcuts-btn');
          await expect(target).toBeVisible();
          const right = await target.evaluate((el) => el.getBoundingClientRect().right);
          expect(right, `width=${width} longLabels=${longLabels}`).toBeLessThanOrEqual(width);
        }
        assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
      } finally {
        collector.dispose();
      }
    }
  });

  test('fits and stacks every shell overlay in open and error states', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'representative overlay profiles');
    test.setTimeout(90_000);

    for (const overlay of OVERLAYS) {
      await withShellPage(
        chromium,
        { width: 360, height: 640 },
        createShellScenario({ role: 'Owner', locale: 'ml-IN', longLabels: true }),
        async (page) => {
          const drawerZIndex = await openMobileOverlay(page, overlay.actionIndex);
          await assertOverlayFit(page, overlay.root, drawerZIndex);
        },
      );
    }

    for (const errorCase of [
      overlayError(3, '.cdk-overlay-pane.create-shop-dialog .ib-modal', 'POST', 'shops', 422, 'Shop.NameRequired', 'create'),
      overlayError(2, '.cdk-overlay-pane.change-password-dialog .ib-modal', 'POST', 'users/me/change-password', 422, 'User.CurrentPasswordInvalid', 'password'),
    ]) {
      await withShellPage(
        chromium,
        { width: 360, height: 640 },
        createShellScenario({ role: 'Owner', declaredErrors: [errorCase.error] }),
        async (page) => {
          const drawerZIndex = await openMobileOverlay(page, errorCase.actionIndex);
          await submitOverlayForm(page, errorCase.form);
          await expect(page.locator(`${errorCase.root} ib-error-banner`)).toBeVisible();
          await assertOverlayFit(page, errorCase.root, drawerZIndex);
        },
      );
    }
  });
});

const CANONICAL_PALETTE_NAMES = ['IB-Default', 'Indigo Ink', 'Cobalt', 'Graphite', 'Lagoon'] as const;

test.describe('Merchant palette', () => {
  test('desktop opens the picker and applies Cobalt', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'desktop topbar appearance control');
    const scenario = createShellScenario({ role: 'Owner' });
    const collector = collectBrowserFailures(page);

    try {
      await installShellFixture(page, scenario);
      await page.goto('/sales');
      await waitForStablePage(page);

      const trigger = page.locator('.shell-utility-controls').getByRole('button', { name: 'Appearance' });
      await expect(trigger).toBeVisible();
      await trigger.focus();
      await page.keyboard.press('Enter');

      const dialog = page.getByRole('dialog', { name: 'Appearance' });
      await expect(dialog).toBeVisible();
      await expect(dialog.getByRole('group', { name: 'Theme' })).toBeVisible();

      const paletteGroup = dialog.getByRole('group', { name: 'Palette' });
      await expect(paletteGroup).toBeVisible();
      await expect(dialog.locator('.ib-theme-field__value')).toHaveText('IB-Default');
      const swatches = paletteGroup.getByRole('button');
      await expect(swatches).toHaveCount(CANONICAL_PALETTE_NAMES.length);
      for (const [index, name] of CANONICAL_PALETTE_NAMES.entries()) {
        await expect(swatches.nth(index)).toHaveAttribute('aria-label', name);
      }
      await expect(swatches.nth(0)).toHaveAttribute('aria-pressed', 'true');

      await paletteGroup.getByRole('button', { name: 'Cobalt', exact: true }).click();
      await expect(paletteGroup.getByRole('button', { name: 'Cobalt', exact: true })).toHaveAttribute('aria-pressed', 'true');
      await expect(dialog.locator('.ib-theme-field__value')).toHaveText('Cobalt');
      await expect(page.locator('html')).toHaveAttribute('data-palette', 'cobalt');
      await expect(page.locator('.app-shell')).toHaveCSS('background-color', 'rgb(237, 242, 252)');

      await page.keyboard.press('Escape');
      await expect(dialog).toHaveCount(0);
      await expect(trigger).toBeFocused();
      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
    }
  });

  test('renders all five palettes in light and dark', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'desktop ten palette/mode combinations');
    const scenario = createShellScenario({ role: 'Owner' });
    const collector = collectBrowserFailures(page);

    try {
      await installShellFixture(page, scenario);
      await page.goto('/sales');
      await waitForStablePage(page);

      await page.locator('.shell-utility-controls').getByRole('button', { name: 'Appearance' }).click();
      const dialog = page.getByRole('dialog', { name: 'Appearance' });
      await expect(dialog).toBeVisible();
      const paletteGroup = dialog.getByRole('group', { name: 'Palette' });

      for (const mode of ['light', 'dark'] as const) {
        const modeLabel = mode === 'light' ? 'Light' : 'Dark';
        await dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: modeLabel }).click();
        for (const spec of APPROVED_PALETTES) {
          const swatch = paletteGroup.getByRole('button', { name: spec.name, exact: true });
          await swatch.click();
          await expect(swatch).toHaveAttribute('aria-pressed', 'true');
          await expect(dialog.locator('.ib-theme-field__value')).toHaveText(spec.name);
          await assertRenderedPalette(page, spec, mode);
        }
      }

      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
    }
  });

  test('profile keyboard and phone touch selection (viewport cases)', async ({ browser, page }, testInfo) => {
    if (testInfo.project.name === 'chromium-desktop') {
      await assertDesktopProfileAndShortcut(page);
      return;
    }
    test.skip(testInfo.project.name !== 'chromium-mobile', 'desktop or phone viewport case');
    await assertPhoneDrawerTouchSelection(browser);
  });

  test('public choice survives reload, sign-in, shop switch and sign-out', async ({ browser }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'desktop public lifecycle persistence');
    const scenario = createShellScenario({ role: 'Owner' });
    const context = await createDesktopPublicContext(browser);
    const page = await context.newPage();
    const collector = collectBrowserFailures(page);

    try {
      await mockExternalRequests(page);
      await installShellRoutes(page, scenario);
      await page.goto('/login');
      await waitForStablePage(page);

      await selectPublicPalette(page, 'Cobalt');
      await assertPublicPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');

      await page.reload();
      await waitForStablePage(page);
      await assertPublicPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');

      await signInAndSwitchToSecondary(page, scenario);
      await signOutAndVerifyPublicPalette(page);
      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
      await context.close();
    }

    await assertFreshContextStartsDefault(browser, scenario);
  });

  test('updates open navigation, portaled controls, bottom rail, and preserves terracotta stripe live @palette-live', async ({
    browser,
    page,
  }, testInfo) => {
    if (testInfo.project.name === 'chromium-desktop') {
      await assertDesktopOpenProfileLivePalette(page);
      return;
    }
    test.skip(testInfo.project.name !== 'chromium-mobile', 'desktop or phone live navigation');
    await assertPhoneOpenDrawerLivePalette(browser);
  });
});

async function assertDesktopOpenProfileLivePalette(page: Page): Promise<void> {
  const initial = APPROVED_PALETTES[1];
  const next = APPROVED_PALETTES[3];
  const scenario = createShellScenario({ role: 'Owner', theme: 'dark', palette: initial.id });
  const collector = collectBrowserFailures(page);
  try {
    await installShellFixture(page, scenario);
    await page.goto('/sales');
    await waitForStablePage(page);

    const profileTrigger = page.locator('.shell-sidebar .ib-profile__trigger');
    await profileTrigger.focus();
    await page.keyboard.press('Enter');
    const profileMenu = page.locator('.ib-profile__popover');
    await expect(profileMenu).toBeVisible();
    await expect(profileMenu).toHaveCSS('background-color', hexToCssRgb(initial.dark.surface));

    const paletteGroup = profileMenu.getByRole('group', { name: 'Palette' });
    await expect(paletteGroup).toBeVisible();
    await expect(paletteGroup.getByRole('button', { name: initial.name, exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(profileMenu.locator('.ib-theme-field__value')).toHaveText(initial.name);

    await switchPaletteViaSiblingTab(page, next.id);
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
    await expect(profileMenu).toBeVisible();
    await expect(profileMenu).toHaveCSS('background-color', hexToCssRgb(next.dark.surface));
    await expect(profileMenu).toHaveCSS('color', hexToCssRgb(next.dark.ink));
    await expect(profileMenu.locator('.ib-theme-field__value')).toHaveText(next.name);
    await expect(paletteGroup.getByRole('button', { name: next.name, exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );

    const stripeColor = await page
      .locator('.shell-sidebar a.ib-nav-link.is-active')
      .evaluate((el) => getComputedStyle(el, '::before').backgroundColor);
    expect(stripeColor).toBe(hexToCssRgb(STATUS_HEX.dark.activeStripe));
    await expectContrastAtLeast(profileMenu.locator('.ib-theme-field__value'), 4.5, 'desktop profile active palette label');

    await page.keyboard.press('Escape');
    await expect(profileMenu).toHaveCount(0);
    await expect(profileTrigger).toBeFocused();
    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
  }
}

async function assertPhoneOpenDrawerLivePalette(
  browser: import('@playwright/test').Browser,
): Promise<void> {
  const initial = APPROVED_PALETTES[1];
  const next = APPROVED_PALETTES[3];
  const scenario = createShellScenario({ role: 'Owner', theme: 'light', palette: initial.id });
  const context = await createMobileTouchShellContext(browser);
  const page = await context.newPage();
  const collector = collectBrowserFailures(page);
  try {
    await installShellFixture(page, scenario);
    await page.goto('/sales');
    await waitForStablePage(page);

    const bottomNav = page.locator('.ib-bottom-nav');
    await expect(bottomNav).toBeVisible();
    await expect(bottomNav).toHaveCSS('background-color', hexToCssRgb(initial.light.rail));

    const opener = page.locator('.mobile-menu-trigger');
    await opener.focus();
    await page.keyboard.press('Enter');
    const drawer = page.locator('.mobile-nav-drawer');
    await expect(drawer).toBeVisible();
    await expect(drawer).toHaveCSS('background-color', hexToCssRgb(initial.light.surface));

    const paletteGroup = drawer.getByRole('group', { name: 'Palette' });
    await expect(paletteGroup).toBeVisible();
    await expect(drawer.locator('.ib-theme-field__value')).toHaveText(initial.name);

    await switchPaletteViaSiblingTab(page, next.id);
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
    await expect(drawer).toBeVisible();
    await expect(drawer).toHaveCSS('background-color', hexToCssRgb(next.light.surface));
    await expect(drawer).toHaveCSS('color', hexToCssRgb(next.light.ink));
    await expect(bottomNav).toHaveCSS('background-color', hexToCssRgb(next.light.rail));
    await expect(drawer.locator('.ib-theme-field__value')).toHaveText(next.name);
    await expect(paletteGroup.getByRole('button', { name: next.name, exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );

    const stripeColor = await drawer
      .locator('a.ib-nav-link.is-active')
      .evaluate((el) => getComputedStyle(el, '::before').backgroundColor);
    expect(stripeColor).toBe(hexToCssRgb(STATUS_HEX.light.activeStripe));
    await expectAxeColorContrastClean(page, '.mobile-nav-drawer');

    await page.keyboard.press('Escape');
    await expect(drawer).toHaveCount(0);
    await expect(opener).toBeFocused();
    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
    await context.close();
  }
}

async function createMobileTouchShellContext(browser: import('@playwright/test').Browser) {
  return browser.newContext({
    viewport: { width: 360, height: 800 },
    hasTouch: true,
    isMobile: true,
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
}

async function createDesktopPublicContext(browser: import('@playwright/test').Browser) {
  return browser.newContext({
    viewport: { width: 1440, height: 900 },
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
}

async function signInAndSwitchToSecondary(page: Page, scenario: ShellScenario): Promise<void> {
  await page.locator('#identifier').fill(scenario.session.user.email);
  await page.locator('#password').fill('ValidPassword1!');
  await page.locator('button[type="submit"]').click();
  await expect(page.locator('.app-shell')).toBeVisible();
  await expect(page.locator('.active-shop-caption').first()).toContainText('Primary');
  await assertShellPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');

  await page.locator('button[aria-label="Switch active shop"]:visible').click();
  const switchRequest = page.waitForRequest(
    (req) => req.method() === 'POST' && req.url() === `${API_BASE}/shops/switch`,
  );
  await page.locator('.shop-menu').getByRole('menuitem').filter({ hasText: 'Secondary' }).click();
  await switchRequest;
  await expect(page.locator('.active-shop-caption').first()).toContainText('Secondary');
  await assertShellPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');
}

async function signOutAndVerifyPublicPalette(page: Page): Promise<void> {
  await page.locator('.shell-sidebar .ib-profile__trigger').click();
  await page.locator('.ib-profile__popover').getByRole('menuitem', { name: 'Logout' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await page.reload();
  await waitForStablePage(page);
  await assertPublicPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');

  await page.goto('/invitations/accept');
  await waitForStablePage(page);
  await assertPublicPaletteState(page, 'cobalt', 'Cobalt', 'rgb(237, 242, 252)');
}

async function selectPublicPalette(page: Page, paletteName: string): Promise<void> {
  const trigger = page.locator('.ib-auth-topbar__controls').getByRole('button', { name: 'Appearance' });
  await expect(trigger).toBeVisible();
  await trigger.click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText('IB-Default');
  const swatch = dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: paletteName, exact: true });
  await swatch.click();
  await expect(swatch).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(paletteName);
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

async function assertPublicPaletteState(
  page: Page,
  expectedId: string,
  expectedLabel: string,
  expectedCanvas: string,
): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-palette', expectedId);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('.ib-auth-shell')).toHaveCSS('background-color', expectedCanvas);
  const stored = await page.evaluate(() => ({
    palette: localStorage.getItem('intelibill.merchant.palette.v1'),
    mode: localStorage.getItem('intelibill.theme.v1'),
  }));
  expect(stored.palette).toBe(expectedId === 'ib-default' ? null : expectedId);
  expect(stored.mode).toBeNull();
  const trigger = page.locator('.ib-auth-topbar__controls').getByRole('button', { name: 'Appearance' });
  await trigger.click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(expectedLabel);
  await expect(
    dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: expectedLabel, exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

async function assertShellPaletteState(
  page: Page,
  expectedId: string,
  expectedLabel: string,
  expectedCanvas: string,
): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-palette', expectedId);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', expectedCanvas);
  const stored = await page.evaluate(() => ({
    palette: localStorage.getItem('intelibill.merchant.palette.v1'),
    mode: localStorage.getItem('intelibill.theme.v1'),
  }));
  expect(stored.palette).toBe(expectedId);
  expect(stored.mode).toBeNull();
  await page.locator('.shell-utility-controls').getByRole('button', { name: 'Appearance' }).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(expectedLabel);
  await expect(
    dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: expectedLabel, exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'System' })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
}

async function assertFreshContextStartsDefault(
  browser: import('@playwright/test').Browser,
  scenario: ShellScenario,
): Promise<void> {
  const freshContext = await createDesktopPublicContext(browser);
  const freshPage = await freshContext.newPage();
  const collector = collectBrowserFailures(freshPage);
  try {
    await mockExternalRequests(freshPage);
    await installShellRoutes(freshPage, scenario);
    await freshPage.goto('/login');
    await waitForStablePage(freshPage);
    await assertPublicPaletteState(freshPage, 'ib-default', 'IB-Default', 'rgb(247, 247, 245)');
    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
    await freshContext.close();
  }
}

async function assertDesktopProfileAndShortcut(page: Page): Promise<void> {
  const scenario = createShellScenario({ role: 'Owner' });
  const collector = collectBrowserFailures(page);
  try {
    await installShellFixture(page, scenario);
    await page.goto('/sales');
    await waitForStablePage(page);

    await assertProfilePaletteKeyboardSelection(page);
    await assertProfilePaletteEscapeAndShortcut(page);
    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
  }
}

async function assertProfilePaletteKeyboardSelection(page: Page): Promise<void> {
  const profileTrigger = page.locator('.shell-sidebar .ib-profile__trigger');
  await profileTrigger.focus();
  await page.keyboard.press('Enter');
  const profileMenu = page.locator('.ib-profile__popover');
  await expect(profileMenu).toBeVisible();

  const paletteGroup = profileMenu.getByRole('group', { name: 'Palette' });
  const defaultSwatch = paletteGroup.getByRole('button', { name: 'IB-Default', exact: true });
  await expect(defaultSwatch).toHaveAttribute('aria-pressed', 'true');
  await expect(profileMenu.locator('.ib-theme-field__value')).toHaveText('IB-Default');

  await defaultSwatch.focus();
  await page.keyboard.press('ArrowRight');
  const indigoSwatch = paletteGroup.getByRole('button', { name: 'Indigo Ink', exact: true });
  await expect(indigoSwatch).toBeFocused();
  await expect(indigoSwatch).toHaveAttribute('aria-pressed', 'true');
  await expect(profileMenu.locator('.ib-theme-field__value')).toHaveText('Indigo Ink');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', 'rgb(241, 242, 247)');
}

async function assertProfilePaletteEscapeAndShortcut(page: Page): Promise<void> {
  const profileTrigger = page.locator('.shell-sidebar .ib-profile__trigger');
  const profileMenu = page.locator('.ib-profile__popover');

  await page.keyboard.press('Escape');
  await expect(profileMenu).toHaveCount(0);
  await expect(profileTrigger).toBeFocused();

  for (const [expectedPref, expectedResolved] of [
    ['light', 'light'],
    ['dark', 'dark'],
    ['system', 'light'],
  ] as const) {
    await page.keyboard.press('Alt+Shift+M');
    await expect(page.locator('html')).toHaveAttribute('data-theme', expectedResolved);
    await expect(page.locator('html')).toHaveAttribute('data-palette', 'indigo-ink');
    expect(await page.evaluate(() => localStorage.getItem('intelibill.theme.v1'))).toBe(expectedPref);
  }
}

async function assertPhoneDrawerTouchSelection(browser: import('@playwright/test').Browser): Promise<void> {
  const scenario = createShellScenario({ role: 'Owner', locale: 'hi-IN' });
  const context = await browser.newContext({
    viewport: { width: 360, height: 800 },
    hasTouch: true,
    isMobile: true,
    locale: 'hi-IN',
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
  const page = await context.newPage();
  const collector = collectBrowserFailures(page);
  try {
    await installShellFixture(page, scenario);
    await page.goto('/sales');
    await waitForStablePage(page);

    await assertPhoneTouchModeAndPaletteSelection(page);
    await assertPhoneDrawerReopenedState(page);
    await assertPhoneKeyboardOpenerFocusReturn(
      page,
      page.locator('.ib-bottom-nav').getByRole('button', { name: 'अधिक' }),
      'Indigo Ink',
      'indigo-ink',
    );
    await assertPhoneKeyboardOpenerFocusReturn(
      page,
      page.locator('.mobile-menu-trigger'),
      'Cobalt',
      'cobalt',
    );

    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
    await context.close();
  }
}

async function assertPhoneTouchModeAndPaletteSelection(page: Page): Promise<void> {
  await page.locator('.mobile-menu-trigger').tap();
  const drawer = page.locator('.mobile-nav-drawer');
  await expect(drawer).toBeVisible();

  const modeGroup = drawer.getByRole('group', { name: 'थीम' });
  await expect(modeGroup.getByRole('button', { name: 'सिस्टम' })).toHaveAttribute('aria-pressed', 'true');
  await modeGroup.getByRole('button', { name: 'डार्क' }).tap();
  await expect(modeGroup.getByRole('button', { name: 'डार्क' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');

  const paletteGroup = drawer.getByRole('group', { name: 'रंग पैलेट' });
  await expect(drawer.locator('.ib-theme-field__value')).toHaveText('IB-Default');
  const swatches = paletteGroup.getByRole('button');
  await expect(swatches).toHaveCount(CANONICAL_PALETTE_NAMES.length);
  for (const [index, name] of CANONICAL_PALETTE_NAMES.entries()) {
    await expect(swatches.nth(index)).toHaveAttribute('aria-label', name);
  }
  await paletteGroup.getByRole('button', { name: 'Lagoon', exact: true }).tap();
  await expect(paletteGroup.getByRole('button', { name: 'Lagoon', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(drawer.locator('.ib-theme-field__value')).toHaveText('Lagoon');
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'lagoon');
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', 'rgb(12, 32, 36)');

  await drawer.locator('button[brnSheetClose]').tap();
  await expect(drawer).toHaveCount(0);
}

async function assertPhoneDrawerReopenedState(page: Page): Promise<void> {
  const drawer = page.locator('.mobile-nav-drawer');
  await page.locator('.mobile-menu-trigger').tap();
  await expect(drawer).toBeVisible();
  await expect(drawer.getByRole('group', { name: 'थीम' }).getByRole('button', { name: 'डार्क' })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await expect(drawer.locator('.ib-theme-field__value')).toHaveText('Lagoon');
  await expect(
    drawer.getByRole('group', { name: 'रंग पैलेट' }).getByRole('button', { name: 'Lagoon', exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await page.keyboard.press('Escape');
  await expect(drawer).toHaveCount(0);
}

async function assertPhoneKeyboardOpenerFocusReturn(
  page: Page,
  opener: import('@playwright/test').Locator,
  paletteName: string,
  expectedId: string,
): Promise<void> {
  await opener.focus();
  await page.keyboard.press('Enter');
  const drawer = page.locator('.mobile-nav-drawer');
  await expect(drawer).toBeVisible();

  const paletteGroup = drawer.getByRole('group', { name: 'रंग पैलेट' });
  const activeSwatch = paletteGroup.locator('button[aria-pressed="true"]');
  await activeSwatch.focus();
  await moveFocusToPaletteSwatch(page, paletteGroup, paletteName);
  await expect(paletteGroup.getByRole('button', { name: paletteName, exact: true })).toBeFocused();
  await expect(drawer.locator('.ib-theme-field__value')).toHaveText(paletteName);
  await expect(page.locator('html')).toHaveAttribute('data-palette', expectedId);

  await page.keyboard.press('Escape');
  await expect(drawer).toHaveCount(0);
  await expect(opener).toBeFocused();
}

async function moveFocusToPaletteSwatch(
  page: Page,
  paletteGroup: import('@playwright/test').Locator,
  paletteName: string,
): Promise<void> {
  const active = paletteGroup.locator('button[aria-pressed="true"]');
  await expect(active).toHaveCount(1);
  for (let step = 0; step < CANONICAL_PALETTE_NAMES.length; step += 1) {
    const current = await active.getAttribute('aria-label');
    if (current === paletteName) {
      return;
    }
    const currentIndex = CANONICAL_PALETTE_NAMES.indexOf(
      current as (typeof CANONICAL_PALETTE_NAMES)[number],
    );
    const nextName = CANONICAL_PALETTE_NAMES[(currentIndex + 1) % CANONICAL_PALETTE_NAMES.length];
    await page.keyboard.press('ArrowRight');
    await expect(paletteGroup.getByRole('button', { name: nextName, exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
  }
  await expect(paletteGroup.getByRole('button', { name: paletteName, exact: true })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
}

async function withShellPage(browserType: BrowserType, viewport: { readonly width: number; readonly height: number }, scenario: ShellScenario, assertion: (page: Page) => Promise<void>): Promise<void> {
  const browser = await browserType.launch();
  const context = await browser.newContext({
    viewport,
    locale: scenario.locale,
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
  const page = await context.newPage();
  const collector = collectBrowserFailures(page);

  try {
    await installShellFixture(page, scenario);
    await page.goto('/sales');
    await waitForStablePage(page);
    await assertion(page);
    assertNoUnexpectedBrowserFailures(
      filterDeclaredShellFailures(collector.failures, scenario),
    );
  } finally {
    collector.dispose();
    await context.close();
    await browser.close();
  }
}

async function assertResponsiveShell(page: Page, viewportWidth: number): Promise<void> {
  const sidebar = page.locator('.shell-sidebar');
  const mobileTrigger = page.locator('.mobile-menu-trigger');
  const sidebarVisible = await sidebar.isVisible();
  const mobileTriggerVisible = await mobileTrigger.isVisible();

  expect(Number(sidebarVisible) + Number(mobileTriggerVisible)).toBe(1);
  expect(sidebarVisible).toBe(viewportWidth > 960);
  expect(mobileTriggerVisible).toBe(viewportWidth <= 960);

  const bounds = await page.evaluate(() => {
    const insideViewport = (element: Element | null) => {
      const box = element?.getBoundingClientRect();
      return !!box && box.left >= 0 && box.right <= innerWidth && box.top >= 0;
    };
    const caption = document.querySelector<HTMLElement>('.active-shop-caption');
    const captionStyle = caption ? getComputedStyle(caption) : null;

    return {
      documentWidth: document.documentElement.scrollWidth,
      shellInside: insideViewport(document.querySelector('.app-shell')),
      headerInside: insideViewport(document.querySelector('.shell-header')),
      sidebarInside: insideViewport(document.querySelector('.shell-sidebar')),
      captionInside: insideViewport(caption),
      captionTruncated:
        !!caption &&
        (caption.scrollWidth <= caption.clientWidth + 1 ||
          captionStyle?.textOverflow === 'ellipsis' ||
          captionStyle?.whiteSpace === 'normal'),
    };
  });

  expect(bounds.documentWidth).toBeLessThanOrEqual(viewportWidth);
  expect(bounds.shellInside).toBe(true);
  expect(bounds.headerInside).toBe(true);
  expect(bounds.captionInside).toBe(true);
  expect(bounds.captionTruncated).toBe(true);
  if (sidebarVisible) {
    expect(bounds.sidebarInside).toBe(true);
    await expect(page.locator('.shell-sidebar a.ib-nav-link').first()).toBeVisible();
    return;
  }

  await mobileTrigger.click();
  const drawer = page.locator('.mobile-nav-drawer');
  await expect(drawer).toBeVisible();
  const drawerMetrics = await drawer.evaluate((element) => {
    const box = element.getBoundingClientRect();
    const mask = element.closest<HTMLElement>('.ib-modal-backdrop');
    return {
      left: box.left,
      right: box.right,
      top: box.top,
      bottom: box.bottom,
      scrollWidth: element.scrollWidth,
      clientWidth: element.clientWidth,
      zIndex: Number.parseInt(getComputedStyle(mask ?? element).zIndex || '0', 10),
    };
  });
  expect(drawerMetrics.left).toBeGreaterThanOrEqual(0);
  expect(drawerMetrics.right).toBeLessThanOrEqual(viewportWidth);
  expect(drawerMetrics.top).toBeGreaterThanOrEqual(0);
  expect(drawerMetrics.scrollWidth).toBeLessThanOrEqual(drawerMetrics.clientWidth);
  expect(drawerMetrics.zIndex).toBeGreaterThan(30);
}

async function assertRoleControls(page: Page, profile: (typeof ROLE_PROFILES)[number]): Promise<void> {
  const profileHeader = page.locator('.shell-sidebar .ib-profile__trigger');
  await profileHeader.click();
  const profileMenu = page.locator('.ib-profile__popover');
  for (const label of ['Profile & security', 'Manage Users', 'Change Password', 'Language', 'Logout']) {
    await expect(profileMenu.getByText(label, { exact: true })).toBeVisible();
  }
  for (const label of profile.profileLabels) {
    await expect(profileMenu.getByText(label, { exact: true })).toBeVisible();
  }
  for (const label of profile.absentLabels) {
    await expect(profileMenu.getByText(label, { exact: true })).toHaveCount(0);
  }

  const featureToggle = page.locator('.offline-sales-toggle');
  if (profile.role === 'Staff') {
    await expect(featureToggle).toHaveCount(0);
  } else {
    await expect(featureToggle).toHaveAttribute(
      'aria-pressed',
      profile.offlineEnabled ? 'true' : 'false',
    );
  }

  const shopTrigger = page.locator('button[aria-label="Switch active shop"]:visible');
  await shopTrigger.click();
  const shopMenu = page.locator('.shop-menu');
  await expect(shopMenu).toBeVisible();
  const menuBounds = await shopMenu.evaluate((element) => {
    const box = element.getBoundingClientRect();
    return {
      left: box.left,
      right: box.right,
      top: box.top,
      bottom: box.bottom,
      zIndex: Number.parseInt(getComputedStyle(element).zIndex, 10),
    };
  });
  expect(menuBounds.left).toBeGreaterThanOrEqual(0);
  expect(menuBounds.right).toBeLessThanOrEqual(1440);
  expect(menuBounds.top).toBeGreaterThanOrEqual(0);
  expect(menuBounds.bottom).toBeLessThanOrEqual(900);
  expect(menuBounds.zIndex).toBeGreaterThan(30);

  await page.locator('.shell-main').click({ position: { x: 1, y: 1 } });
  await expect(shopMenu).toHaveCount(0);
  await shopTrigger.click();
  const switchRequest = page.waitForRequest(
    (request) =>
      request.method() === 'POST' &&
      request.url() === `${API_BASE}/shops/switch`,
  );
  await shopMenu.getByRole('menuitem').filter({ hasText: 'Secondary' }).click();
  await switchRequest;
  await expect(shopMenu).toHaveCount(0);
}

async function assertOverlayFit(page: Page, rootSelector: string, coveredZIndex: number): Promise<void> {
  const root = page.locator(rootSelector);
  await expect(root).toBeVisible();
  await expect(root.locator('.ib-modal__header button')).toBeVisible();

  const metrics = await root.evaluate((element) => {
    const box = element.getBoundingClientRect();
    const scrollBody = element.querySelector<HTMLElement>('.ib-modal__body');
    return {
      left: box.left,
      right: box.right,
      top: box.top,
      bottom: box.bottom,
      rootZIndex: Number.parseInt(
        getComputedStyle(element.closest<HTMLElement>('.cdk-overlay-container, .ib-modal-backdrop') ?? element).zIndex,
        10,
      ),
      scrollOverflow: scrollBody ? getComputedStyle(scrollBody).overflowY : '',
    };
  });
  expect(metrics.left).toBeGreaterThanOrEqual(0);
  expect(metrics.right).toBeLessThanOrEqual(360);
  expect(metrics.top).toBeGreaterThanOrEqual(0);
  expect(metrics.bottom).toBeLessThanOrEqual(640);
  expect(metrics.rootZIndex).toBeGreaterThan(coveredZIndex);
  expect(['auto', 'scroll']).toContain(metrics.scrollOverflow);

  const lastAction = root.locator('button').last();
  await lastAction.scrollIntoViewIfNeeded();
  await expect(lastAction).toBeVisible();
}

async function openMobileOverlay(page: Page, actionIndex: number): Promise<number> {
  await page.locator('.mobile-menu-trigger').click();
  const drawer = page.locator('.mobile-nav-drawer');
  await expect(drawer).toBeVisible();
  const zIndex = await drawer.evaluate((element) =>
    Number.parseInt(
      getComputedStyle(element.closest<HTMLElement>('.ib-modal-backdrop') ?? element).zIndex,
      10,
    ),
  );
  await drawer
    .locator('.mobile-nav-drawer__group')
    .last()
    .locator('button.mobile-nav-drawer__link')
    .nth(actionIndex)
    .click();
  return zIndex;
}

async function submitOverlayForm(page: Page, form: OverlayForm): Promise<void> {
  if (form === 'create') {
    await page.locator('#shop-name').fill('Audit Error Shop');
    await page.locator('#shop-address').fill('123 Audit Avenue');
    await page.locator('#shop-city').fill('Bengaluru');
    await page.locator('#shop-state').fill('Karnataka');
    await page.locator('#shop-pincode').fill('560001');
    await page.locator('.cdk-overlay-pane.create-shop-dialog button[type="submit"]').click();
    return;
  }
  await page.locator('#current-password').fill('CurrentPassword1!');
  await page.locator('#new-password').fill('NewPassword1!');
  await page.locator('#confirm-new-password').fill('NewPassword1!');
  await page.locator('.cdk-overlay-pane.change-password-dialog button[type="submit"]').click();
}

function overlayError(actionIndex: number, root: string, method: string, path: string, status: number, title: string, form: OverlayForm) {
  return {
    actionIndex,
    root,
    error: { method, url: `${API_BASE}/${path}`, status, body: { title } },
    form,
  };
}
