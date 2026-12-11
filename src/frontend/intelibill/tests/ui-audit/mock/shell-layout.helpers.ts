import { expect, type BrowserType, type Page } from '@playwright/test';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures, waitForStablePage } from '../support/audit-page';
import { filterDeclaredShellFailures, installShellFixture, type ShellScenario } from '../fixtures/shell.fixture';

export const API_BASE = 'http://localhost:5277/api';
export const ROLE_PROFILES = [
  { role: 'Owner', offlineEnabled: true, profileLabels: ['Add Shop', 'Manage Shop'], absentLabels: [] },
  { role: 'Manager', offlineEnabled: false, profileLabels: ['Manage Shop'], absentLabels: ['Add Shop'] },
  { role: 'Staff', offlineEnabled: false, profileLabels: [], absentLabels: ['Add Shop', 'Manage Shop'] },
] as const;
export const OVERLAYS = [
  { actionIndex: 3, root: '.cdk-overlay-pane.create-shop-dialog .ib-modal' },
  { actionIndex: 2, root: '.cdk-overlay-pane.change-password-dialog .ib-modal' },
] as const;
type OverlayForm = 'create' | 'password';

export async function withShellPage(browserType: BrowserType, viewport: {
  readonly width: number;
  readonly height: number
}, scenario: ShellScenario, assertion: (page: Page) => Promise<void>): Promise<void> {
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

export async function assertResponsiveShell(page: Page, viewportWidth: number): Promise<void> {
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

export async function assertRoleControls(page: Page, profile: (typeof ROLE_PROFILES)[number]): Promise<void> {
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

export async function assertOverlayFit(page: Page, rootSelector: string, coveredZIndex: number): Promise<void> {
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

export async function openMobileOverlay(page: Page, actionIndex: number): Promise<number> {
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

export async function submitOverlayForm(page: Page, form: OverlayForm): Promise<void> {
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

export function overlayError(actionIndex: number, root: string, path: string, title: string, form: OverlayForm) {
  return {
    actionIndex,
    root,
    error: { method: 'POST', url: `${API_BASE}/${path}`, status: 422, body: { title } },
    form,
  };
}
