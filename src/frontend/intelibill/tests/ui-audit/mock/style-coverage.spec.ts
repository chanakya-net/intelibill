import { expect, test, type Page } from '@playwright/test';

import {
  APPROVED_PALETTES,
  hexToCssRgb,
  type ApprovedPaletteSpec,
} from '../fixtures/palette-audit.helper';
import { ROUTE_MANIFEST } from '../route-manifest';
import {
  buildScenarioCatalog,
  installPaletteRouteFixture,
  runCoverageScenario,
  writePaletteRouteEvidence,
  type CoverageScenario,
  type PaletteRouteRecord,
} from '../support/css-coverage';
import { waitForStablePage } from '../support/audit-page';

const COVERAGE_SCENARIOS = buildScenarioCatalog(ROUTE_MANIFEST);
const PALETTE_SWEEP_ROUTES = COVERAGE_SCENARIOS.filter(
  (scenario) =>
    scenario.kind === 'core' &&
    scenario.state === 'default' &&
    scenario.viewport === 'desktop' &&
    (scenario.zone === 'shell' || scenario.zone === 'standalone-print'),
);

test.describe('complete mocked Chromium CSS coverage catalog', () => {
  for (const scenario of COVERAGE_SCENARIOS) {
    test(scenario.id, async ({ context, page }, testInfo) => {
      test.skip(
        testInfo.project.name !== `chromium-${scenario.viewport}`,
        `scenario belongs to ${scenario.viewport} coverage`,
      );
      test.setTimeout(45_000);

      await runCoverageScenario({ context, page, scenario });
    });
  }
});

test.describe('merchant palette route sweep', () => {
  test('sweeps all 64 shell and 7 standalone routes with Cobalt Light desktop and Lagoon Dark phone @palette-route', async ({
    page,
  }, testInfo) => {
    test.setTimeout(180_000);
    const isMobile = testInfo.project.name === 'chromium-mobile';
    const spec = isMobile ? APPROVED_PALETTES[3] : APPROVED_PALETTES[1];
    const mode = isMobile ? 'dark' : 'light';
    const records: PaletteRouteRecord[] = [];

    expect(PALETTE_SWEEP_ROUTES.filter((s) => s.zone === 'shell')).toHaveLength(64);
    expect(PALETTE_SWEEP_ROUTES.filter((s) => s.zone === 'standalone-print')).toHaveLength(7);

    await installPaletteRouteFixture(page, { role: 'Owner', palette: spec.id, mode });
    for (const scenario of PALETTE_SWEEP_ROUTES) {
      records.push(await verifyPaletteRouteEntry(page, scenario, spec, mode, isMobile));
    }

    const evidencePath = await writePaletteRouteEvidence(isMobile ? 'mobile' : 'desktop', records);
    expect(evidencePath).toContain('.ui-audit/palette-routes/');
    expect(records.filter((r) => r.outcome === 'themed-shell')).toHaveLength(64);
    expect(records.filter((r) => r.outcome === 'standalone-print-paper-exception')).toHaveLength(7);
  });

  test('verifies Manager and Staff allowed and redirected role routes preserve palette @palette-route', async ({
    context,
  }, testInfo) => {
    test.setTimeout(90_000);
    const isMobile = testInfo.project.name === 'chromium-mobile';
    const spec = isMobile ? APPROVED_PALETTES[3] : APPROVED_PALETTES[1];
    const mode = isMobile ? 'dark' : 'light';

    const managerPage = await context.newPage();
    try {
      await installPaletteRouteFixture(managerPage, { role: 'Manager', palette: spec.id, mode });
      for (const url of ['/services', '/dashboard', '/discounts', '/sales/profit-loss', '/inventory']) {
        await managerPage.goto(url);
        await waitForStablePage(managerPage);
        await assertShellLeafThemed(managerPage, spec, mode, isMobile);
        expect(new URL(managerPage.url()).pathname).toBe(url);
      }
    } finally {
      await managerPage.close();
    }

    const staffPage = await context.newPage();
    try {
      await installPaletteRouteFixture(staffPage, { role: 'Staff', palette: spec.id, mode });
      for (const url of ['/sales/new', '/sales', '/inventory', '/billing']) {
        await staffPage.goto(url);
        await waitForStablePage(staffPage);
        await assertShellLeafThemed(staffPage, spec, mode, isMobile);
        expect(new URL(staffPage.url()).pathname).toBe(url);
      }

      for (const restricted of ['/services', '/dashboard', '/discounts']) {
        await staffPage.goto(restricted);
        await waitForStablePage(staffPage);
        await assertShellLeafThemed(staffPage, spec, mode, isMobile);
        await expect(staffPage).not.toHaveURL(new RegExp(`${restricted}$`));
      }
    } finally {
      await staffPage.close();
    }
  });
});

async function verifyPaletteRouteEntry(
  page: Page,
  scenario: CoverageScenario,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<PaletteRouteRecord> {
  await page.goto(scenario.url);
  await waitForStablePage(page);
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);

  if (scenario.zone === 'standalone-print') {
    await expect(page.locator('app-root router-outlet + *, app-root main').first()).toBeVisible();
    const resolvedPath = new URL(page.url()).pathname;
    expect(resolvedPath, `route ${scenario.route} unexpectedly redirected`).toBe(scenario.url);
    const leaf = await readStandaloneLeafSummary(page);
    expect(leaf.tag.length).toBeGreaterThan(0);
    await page.emulateMedia({ media: 'print' });
    const printBg = await page.evaluate(() => getComputedStyle(document.body).backgroundColor);
    const printInk = await page.evaluate(() => getComputedStyle(document.body).color);
    await page.emulateMedia({ media: 'screen' });
    expect(printBg).toBe('rgb(255, 255, 255)');
    expect(printInk).toBe('rgb(24, 24, 27)');
    return {
      route: scenario.route,
      url: scenario.url,
      resolvedPath,
      zone: scenario.zone,
      role: 'owner',
      palette: spec.id,
      mode,
      outcome: 'standalone-print-paper-exception',
      leafTag: leaf.tag,
      leafTextSample: leaf.text,
    };
  }

  const leaf = await assertShellLeafThemed(page, spec, mode, isMobile);
  const resolvedPath = new URL(page.url()).pathname;
  expect(resolvedPath, `route ${scenario.route} unexpectedly redirected`).toBe(scenario.url);
  return {
    route: scenario.route,
    url: scenario.url,
    resolvedPath,
    zone: scenario.zone,
    role: 'owner',
    palette: spec.id,
    mode,
    outcome: 'themed-shell',
    leafTag: leaf.tag,
    leafTextSample: leaf.text,
  };
}

async function assertShellLeafThemed(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<{ readonly tag: string; readonly text: string }> {
  await expect(page.locator('.app-shell')).toBeVisible();
  await expect(page.locator('.app-shell')).toHaveCSS('background-color', hexToCssRgb(spec[mode].canvas));
  await expect(page.locator('.app-shell')).toHaveCSS('color', hexToCssRgb(spec[mode].ink));
  const rail = isMobile ? page.locator('.ib-bottom-nav') : page.locator('.shell-sidebar');
  await expect(rail).toHaveCSS('background-color', hexToCssRgb(spec[mode].rail));

  const leaf = await page.evaluate(() => {
    const outlet = document.querySelector('.shell-main router-outlet');
    const mounted = outlet?.nextElementSibling as HTMLElement | null;
    return {
      tag: mounted?.tagName.toLowerCase() ?? '',
      text: (mounted?.innerText ?? '').replace(/\s+/g, ' ').trim().slice(0, 80),
    };
  });
  expect(leaf.tag.length).toBeGreaterThan(0);
  expect(leaf.text.length).toBeGreaterThan(0);
  return leaf;
}

async function readStandaloneLeafSummary(page: Page): Promise<{ readonly tag: string; readonly text: string }> {
  return page.evaluate(() => {
    const mounted = document.querySelector<HTMLElement>('app-root router-outlet + *, app-root main');
    return {
      tag: mounted?.tagName.toLowerCase() ?? '',
      text: (mounted?.innerText ?? '').replace(/\s+/g, ' ').trim().slice(0, 80),
    };
  });
}
