import { chromium, expect, firefox, test, webkit } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  mockExternalRequests,
  waitForStablePage,
} from '../support/audit-page';
import {
  SHELL_ENGLISH_VIEWPORTS,
  SHELL_LOCALE_VIEWPORTS,
  createShellScenario,
  filterDeclaredShellFailures,
  installShellFixture,
  installShellRoutes,
} from '../fixtures/shell.fixture';
import { APPROVED_PALETTES, assertRenderedPalette } from '../fixtures/palette-audit.helper';
import {
  CANONICAL_PALETTE_NAMES,
  assertDesktopProfileAndShortcut,
  assertPhoneDrawerTouchSelection,
  createDesktopPublicContext,
  selectPublicPalette,
  assertPublicPaletteState,
  signInAndSwitchToSecondary,
  signOutAndVerifyPublicPalette,
  assertFreshContextStartsDefault,
  assertDesktopOpenProfileLivePalette,
  assertPhoneOpenDrawerLivePalette,
} from './shell-palette.helpers';
import {
  API_BASE,
  withShellPage,
  assertResponsiveShell,
  ROLE_PROFILES,
  assertRoleControls,
  OVERLAYS,
  openMobileOverlay,
  assertOverlayFit,
  overlayError,
  submitOverlayForm,
} from './shell-layout.helpers';

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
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

  // eslint-disable-next-line no-empty-pattern -- Playwright requires destructuring before the testInfo argument.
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

  // eslint-disable-next-line no-empty-pattern -- Playwright requires destructuring before the testInfo argument.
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

  // eslint-disable-next-line no-empty-pattern -- Playwright requires destructuring before the testInfo argument.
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
      overlayError(3, '.cdk-overlay-pane.create-shop-dialog .ib-modal', 'shops', 'Shop.NameRequired', 'create'),
      overlayError(
        2,
        '.cdk-overlay-pane.change-password-dialog .ib-modal',
        'users/me/change-password',
        'User.CurrentPasswordInvalid',
        'password'
      ),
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

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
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

  test('updates open navigation, portaled controls, bottom rail, and recolors the active stripe live @palette-live', async ({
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
