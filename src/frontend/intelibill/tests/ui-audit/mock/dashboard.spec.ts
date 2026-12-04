import {
  chromium,
  expect,
  firefox,
  test,
  webkit,
  type BrowserType,
  type Page,
} from '@playwright/test';

import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { SHELL_ENGLISH_VIEWPORTS, SHELL_LOCALE_VIEWPORTS } from '../fixtures/shell.fixture';
import {
  createDashboardScenario,
  filterDeclaredDashboardFailures,
  installDashboardFixture,
  type DashboardScenario,
} from '../fixtures/dashboard.fixture';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  waitForStablePage,
} from '../support/audit-page';

const MANAGEMENT_ROLES = ['Owner', 'Manager'] as const;
const BROWSER_TYPES = [chromium, firefox, webkit] as const;
// Chart.js paints the bottom legend into the canvas, so the legend is probed as the
// bottom band of the bitmap rather than through the DOM.
const CHART_LEGEND_BAND_RATIO = 0.15;
const CHART_MIN_PAINTED_RATIO = 0.001;

test.describe('dashboard', () => {
  for (const state of ['normal', 'empty'] as const) {
    test(`styles profit and cancellation summaries for ${state} data`, async ({ page }, testInfo) => {
      await openDashboard(page, createDashboardScenario({ state }));
      await page.screenshot({ path: testInfo.outputPath('dashboard-summary.png'), fullPage: true });

      const economics = page.getByTestId('dashboard-economics');
      const cancellation = page.getByTestId('cancellation-summary');
      await expect(economics).toBeVisible();
      await expect(economics).toContainText('Full-period classified operating profit');
      await expect(cancellation).toContainText(state === 'empty' ? '₹0.00' : '₹200.00');
      await expect(economics).toContainText(state === 'empty' ? '₹0.00' : '₹48,168.75');
      await expect(page.getByText('Uses recorded goods costs.', { exact: false })).toBeVisible();

      // These summaries used to be unstyled paragraphs below the card grid.
      for (const summary of [economics, cancellation]) {
        const inset = await summary.evaluate((element) => parseFloat(getComputedStyle(element).paddingLeft));
        expect(inset).toBeGreaterThanOrEqual(12);
      }

      const details = page.locator('app-dashboard-kpi-cards details');
      const limitation = details.getByText('Historical cost snapshots are preserved.');
      await expect(details).not.toHaveAttribute('open');
      await expect(limitation).toBeHidden();
      await details.locator('summary').focus();
      await page.keyboard.press('Enter');
      await expect(limitation).toBeVisible();
      await expect(details.locator('ul')).toHaveCSS('list-style-type', 'disc');
      await assertDashboardBounds(page, page.viewportSize()!.width);
      await details.locator('summary').press('Space');
      await expect(limitation).toBeHidden();
    });
  }

  test('hides operating profit summary when unavailable', async ({ page }) => {
    const base = createDashboardScenario();
    const scenario: DashboardScenario = {
      ...base,
      dashboard: {
        ...base.dashboard!,
        economics: {
          ...base.dashboard!.economics!,
          operatingProfit: null,
          operatingProfitStatus: 'UnclassifiedExpenses',
          unclassifiedExpenseCount: 1,
          unclassifiedExpenseAmount: 20,
        },
      },
    };
    await openDashboard(page, scenario);
    await expect(page.getByTestId('dashboard-economics')).toHaveCount(0);
    await expect(page.getByTestId('cancellation-summary')).toBeVisible();
    await assertDashboardBounds(page, page.viewportSize()!.width);
  });

  test('redirects staff to sales and renders dashboard for management roles', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'representative role profiles');

    for (const role of MANAGEMENT_ROLES) {
      await withDashboardPage(
        chromium,
        { width: 1440, height: 900 },
        createDashboardScenario({ role }),
        async (page) => {
          await expect(page.locator('.dashboard-page')).toBeVisible();
          await expect(page).toHaveURL(/\/dashboard$/);
        },
      );
    }

    await withDashboardPage(
      chromium,
      { width: 1440, height: 900 },
      createDashboardScenario({ role: 'Staff' }),
      async (page) => {
        await expect(page).toHaveURL(/\/sales$/);
        await expect(page.locator('.dashboard-page')).toHaveCount(0);
      },
    );
  });

  test('renders populated dashboard without unexpected failures', async ({ page }) => {
    const scenario = createDashboardScenario();
    const collector = collectBrowserFailures(page);

    try {
      await openDashboard(page, scenario);
      await expect(page.locator('.dashboard-page')).toBeVisible();
      await expect(page.locator('ib-page-header h1')).toBeVisible();
      await expect(page.locator('ib-page-header .ib-subtitle')).toBeVisible();
      await expect(page.locator('.dashboard-header__meta ib-tag')).toBeVisible();
      await expect(page.locator('.dashboard-header__controls .ib-segmented__item')).toHaveCount(3);
      await expect(
        page.locator('.dashboard-header__controls .ib-segmented__item[aria-pressed="true"]'),
      ).toHaveCount(1);
      await expect(page.locator('.kpi-cards article')).toHaveCount(8);
      await expect(page.getByTestId('sales-revenue-card')).toBeVisible();
      await expect(page.getByTestId('expenses-kpi-value')).toBeVisible();
      await expect(page.locator('.dashboard-charts ib-card')).toHaveCount(2);
      await expect(page.locator('.dashboard-charts ib-card h2')).toHaveCount(2);
      await expect(page.locator('.dashboard-charts ib-card canvas')).toHaveCount(2);
      await expect(page.locator('.latest-sales-list__item')).toHaveCount(3);
      await expect(page.locator('.alerts-list__item')).toHaveCount(3);
      await expect(page.locator('.alerts-list__item ib-tag')).toHaveCount(3);
      await expect(page.locator('.dashboard-quick-actions__btn')).toHaveCount(5);
      await assertChartCanvasesRendered(page);
      assertNoUnexpectedBrowserFailures(
        filterDeclaredDashboardFailures(collector.failures, scenario),
      );
    } finally {
      collector.dispose();
    }
  });

  test('renders loading, error, and empty dashboard states', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'representative response states');

    await withDashboardPage(
      chromium,
      { width: 360, height: 800 },
      createDashboardScenario({ state: 'loading' }),
      async (page) => {
        await expect(page.locator('.dashboard-page__loading[aria-busy="true"]')).toBeVisible();
        await expect(page.locator('.dashboard-page__loading p-progressspinner')).toBeVisible();
        await expect(page.locator('.dashboard-quick-actions')).toHaveCount(0);
      },
    );

    await withDashboardPage(
      chromium,
      { width: 360, height: 800 },
      createDashboardScenario({ state: 'error' }),
      async (page) => {
        await expect(page.locator('.dashboard-page__error')).toHaveText(
          'Unable to load dashboard.',
        );
        await expect(page.locator('.dashboard-quick-actions__button')).toHaveCount(5);
        await assertDashboardBounds(page, 360);
      },
    );

    await withDashboardPage(
      chromium,
      { width: 360, height: 800 },
      createDashboardScenario({ state: 'empty' }),
      async (page) => {
        await expect(page.locator('.latest-sales-panel__empty')).toBeVisible();
        await expect(page.locator('.alerts-panel__empty')).toBeVisible();
        await expect(page.locator('.kpi-card')).toHaveCount(8);
        await expect(page.getByTestId('sales-revenue-value')).toContainText('₹0');
        await expect(page.locator('.dashboard-chart-card canvas')).toHaveCount(2);
        await assertChartCanvasesRendered(page);
        await assertDashboardBounds(page, 360);
      },
    );
  });

  test('keeps large values and long labels inside every English viewport', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual browser and viewport matrix');
    test.setTimeout(240_000);

    for (const browserType of BROWSER_TYPES) {
      for (const viewport of SHELL_ENGLISH_VIEWPORTS) {
        await withDashboardPage(
          browserType,
          viewport,
          createDashboardScenario({ state: 'large' }),
          async (page) => {
            await assertDashboardBounds(page, viewport.width);
            await assertResponsiveGrids(page, viewport.width);
            await assertLongContentFits(page);
            await assertChartCanvasesRendered(page);
          },
        );
      }
    }
  });

  test('renders localized dashboards inside mobile and desktop widths', async ({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual locale matrix');
    // 9 languages x 2 viewports x 3 scenarios, each with its own browser launch.
    test.setTimeout(480_000);

    for (const locale of SUPPORTED_LANGUAGES) {
      for (const viewport of SHELL_LOCALE_VIEWPORTS) {
        await withDashboardPage(
          chromium,
          viewport,
          createDashboardScenario({ state: 'long-label', locale }),
          async (page) => {
            await expect(page.locator('.kpi-label').first()).not.toHaveText(
              'dashboard.kpis.salesRevenue',
            );
            await expect(page.locator('.dashboard-chart-card h2').first()).not.toHaveText(
              'dashboard.charts.salesTrend',
            );
            await expect(page.locator('.dashboard-quick-actions__button').first()).not.toHaveText(
              'dashboard.quickActions.newSale',
            );
            await assertDashboardBounds(page, viewport.width);
            await assertResponsiveGrids(page, viewport.width);
            await assertLongContentFits(page);
          },
        );
        await withDashboardPage(
          chromium,
          viewport,
          createDashboardScenario({ state: 'empty', locale }),
          async (page) => {
            await expect(page.locator('.latest-sales-panel__empty')).not.toContainText(
              'dashboard.latestSales.',
            );
            await expect(page.locator('.alerts-panel__empty')).not.toHaveText(
              'dashboard.alerts.empty',
            );
            await assertDashboardBounds(page, viewport.width);
          },
        );
        await withDashboardPage(
          chromium,
          viewport,
          createDashboardScenario({ state: 'error', locale }),
          async (page) => {
            await expect(page.locator('.dashboard-page__error')).not.toHaveText(
              'dashboard.errors.loadFailed',
            );
            await assertDashboardBounds(page, viewport.width);
          },
        );
      }
    }
  });
});

async function withDashboardPage(
  browserType: BrowserType,
  viewport: { readonly width: number; readonly height: number },
  scenario: DashboardScenario,
  assertion: (page: Page) => Promise<void>,
): Promise<void> {
  const browser = await browserType.launch();
  const context = await browser.newContext({
    viewport,
    locale: scenario.shell.locale,
    timezoneId: 'Asia/Kolkata',
    colorScheme: 'light',
    reducedMotion: 'reduce',
    serviceWorkers: 'block',
    baseURL: 'http://127.0.0.1:4300',
  });
  const page = await context.newPage();
  const collector = collectBrowserFailures(page);

  try {
    await openDashboard(page, scenario);
    await assertion(page);
    assertNoUnexpectedBrowserFailures(
      filterDeclaredDashboardFailures(collector.failures, scenario),
    );
  } finally {
    collector.dispose();
    await context.close();
    await browser.close();
  }
}

async function openDashboard(page: Page, scenario: DashboardScenario): Promise<void> {
  await installDashboardFixture(page, scenario);
  await page.clock.setFixedTime(new Date('2026-07-29T09:30:00+05:30'));
  await page.goto('/dashboard');
  await waitForStablePage(page);
}

async function assertDashboardBounds(page: Page, viewportWidth: number): Promise<void> {
  const metrics = await page.evaluate(() => {
    const dashboard = document.querySelector<HTMLElement>('.dashboard-page');
    const outside = dashboard
      ? [dashboard, ...dashboard.querySelectorAll<HTMLElement>('*')]
          .filter((element) => {
            const box = element.getBoundingClientRect();
            return box.left < -1 || box.right > innerWidth + 1;
          })
          .slice(0, 20)
          .map((element) => ({
            element: `${element.tagName.toLowerCase()}.${element.className}`,
            right: Math.round(element.getBoundingClientRect().right),
            scrollWidth: element.scrollWidth,
            clientWidth: element.clientWidth,
          }))
      : ['dashboard missing'];

    return { documentWidth: document.documentElement.scrollWidth, outside };
  });

  expect(metrics).toEqual({
    documentWidth: expect.any(Number),
    outside: [],
  });
  expect(metrics.documentWidth).toBeLessThanOrEqual(viewportWidth);
}

async function assertResponsiveGrids(page: Page, viewportWidth: number): Promise<void> {
  const expected = {
    kpis: viewportWidth <= 640 ? 1 : viewportWidth <= 1100 ? 2 : 4,
    charts: viewportWidth <= 960 ? 1 : 2,
    panels: viewportWidth <= 1100 ? 1 : 2,
    quickActions: viewportWidth <= 640 ? 1 : viewportWidth <= 1100 ? 2 : 5,
  };
  const actual = await page.evaluate(() => {
    const columns = (selector: string) =>
      getComputedStyle(document.querySelector<HTMLElement>(selector)!)
        .gridTemplateColumns.split(' ')
        .filter(Boolean).length;
    return {
      kpis: columns('.kpi-cards'),
      charts: columns('.dashboard-charts'),
      panels: columns('.dashboard-panels'),
      quickActions: columns('.dashboard-quick-actions'),
    };
  });

  expect(actual).toEqual(expected);
}

async function assertLongContentFits(page: Page): Promise<void> {
  const overflow = await page.evaluate(() => {
    const selectors = [
      '.kpi-value',
      '.kpi-change',
      '.dashboard-hero h1',
      '.dashboard-hero__period-pill',
      '.latest-sales-list__customer',
      '.alerts-list__badge',
      '.alerts-list__message',
      '.dashboard-quick-actions__btn span',
    ];

    return selectors.flatMap((selector) =>
      [...document.querySelectorAll<HTMLElement>(selector)]
        .filter((element) => element.scrollWidth > element.clientWidth + 1)
        .map(() => selector),
    );
  });

  expect(overflow).toEqual([]);
  const invoicesTruncateInsideViewport = await page
    .locator('.latest-sales-list__invoice')
    .evaluateAll((elements) =>
      elements.every((element) => {
        const box = element.getBoundingClientRect();
        const style = getComputedStyle(element);
        return (
          box.left >= -1 &&
          box.right <= innerWidth + 1 &&
          style.overflow === 'hidden' &&
          style.textOverflow === 'ellipsis'
        );
      }),
    );
  expect(invoicesTruncateInsideViewport).toBe(true);
}

interface ChartCanvasProbe {
  readonly width: number;
  readonly height: number;
  readonly area: number;
  readonly painted: number;
  readonly legendPainted: number;
}

async function probeChartCanvases(page: Page): Promise<ChartCanvasProbe[]> {
  return page.locator('.dashboard-charts ib-card canvas').evaluateAll(
    (elements, bandRatio) =>
      elements.map((element) => {
        const canvas = element as HTMLCanvasElement;
        const box = canvas.getBoundingClientRect();
        const context = canvas.getContext('2d')!;
        const { data } = context.getImageData(0, 0, canvas.width, canvas.height);
        const legendFirstRow = Math.floor(canvas.height * (1 - bandRatio));
        let painted = 0;
        let legendPainted = 0;

        for (let offset = 3; offset < data.length; offset += 4) {
          if (data[offset] === 0) {
            continue;
          }
          painted += 1;
          if (Math.floor(offset / 4 / canvas.width) >= legendFirstRow) {
            legendPainted += 1;
          }
        }

        return {
          width: box.width,
          height: box.height,
          area: canvas.width * canvas.height,
          painted,
          legendPainted,
        };
      }),
    CHART_LEGEND_BAND_RATIO,
  );
}

async function assertChartCanvasesRendered(page: Page): Promise<void> {
  const canvases = await probeChartCanvases(page);

  expect(canvases).toHaveLength(2);
  for (const canvas of canvases) {
    expect(canvas.width).toBeGreaterThan(0);
    expect(canvas.height).toBeGreaterThan(0);
    expect(canvas.painted).toBeGreaterThan(canvas.area * CHART_MIN_PAINTED_RATIO);
    expect(canvas.legendPainted).toBeGreaterThan(0);
  }
}
