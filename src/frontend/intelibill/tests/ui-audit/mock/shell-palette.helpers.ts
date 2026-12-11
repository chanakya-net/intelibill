import type { Browser, Locator } from '@playwright/test';
import { expect, type Page } from '@playwright/test';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  mockExternalRequests,
  waitForStablePage,
} from '../support/audit-page';
import {
  createShellScenario,
  filterDeclaredShellFailures,
  installShellFixture,
  installShellRoutes,
  type ShellScenario,
} from '../fixtures/shell.fixture';
import {
  APPROVED_PALETTES,
  expectAxeColorContrastClean,
  expectContrastAtLeast,
  hexToCssRgb,
  switchPaletteViaSiblingTab,
} from '../fixtures/palette-audit.helper';
import { API_BASE } from './shell-layout.helpers';

export const CANONICAL_PALETTE_NAMES = ['IB-Default', 'Indigo Ink', 'Cobalt', 'Graphite', 'Lagoon'] as const;

export async function assertDesktopOpenProfileLivePalette(page: Page): Promise<void> {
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
    expect(stripeColor).toBe(hexToCssRgb(next.dark.primary));
    await expectContrastAtLeast(profileMenu.locator('.ib-theme-field__value'), 4.5, 'desktop profile active palette label');

    await page.keyboard.press('Escape');
    await expect(profileMenu).toHaveCount(0);
    await expect(profileTrigger).toBeFocused();
    assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
  } finally {
    collector.dispose();
  }
}

export async function assertPhoneOpenDrawerLivePalette(
  browser: Browser,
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
    expect(stripeColor).toBe(hexToCssRgb(next.light.primary));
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

async function createMobileTouchShellContext(browser: Browser) {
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

export async function createDesktopPublicContext(browser: Browser) {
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

export async function signInAndSwitchToSecondary(page: Page, scenario: ShellScenario): Promise<void> {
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

export async function signOutAndVerifyPublicPalette(page: Page): Promise<void> {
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

export async function selectPublicPalette(page: Page, paletteName: string): Promise<void> {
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

export async function assertPublicPaletteState(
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

export async function assertFreshContextStartsDefault(
  browser: Browser,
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

export async function assertDesktopProfileAndShortcut(page: Page): Promise<void> {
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

export async function assertPhoneDrawerTouchSelection(browser: Browser): Promise<void> {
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
  opener: Locator,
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
  paletteGroup: Locator,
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
