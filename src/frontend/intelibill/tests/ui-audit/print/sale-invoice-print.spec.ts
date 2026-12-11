import { requiredValue } from '../../helpers/required-value';
import { expect, test, type Page, type Route } from '@playwright/test';
import { collectBrowserFailures, waitForStablePage } from '../support/audit-page';
import {
  DENSE_SALE,
  LARGE_VALUE_SALE,
  LONG_ADDRESS_SALE,
  LONG_DESCRIPTION_TAIL_MARKER,
  NORMAL_SALE,
  OPTIONAL_FIELDS_SALE,
  createSaleInvoiceScenario,
  type SaleInvoiceScenario,
} from '../fixtures/sale-invoices.fixture';
import { installShellFixture } from '../fixtures/shell.fixture';
import { APPROVED_PALETTES, PALETTE_MODE_MATRIX } from '../fixtures/palette-audit.helper';
import { assertScreenAppearance, printAppearance, selectScreenAppearance } from './palette-print.helper';
import type { SaleDto } from '../../../src/app/features/sales/services/sale.models';
import type { SaleInvoiceApiState } from '../fixtures/sale-invoices.fixture';
import {
  assertA4Totals,
  assertA4Output,
  assertNoClippingOrOverlap,
  formatCurrency,
  assertThermalTotals,
  assertThermalOutput,
  assertNoClippingOrOverlapThermal,
  type DeclaredError,
  assertOnlyDeclaredFailures,
} from './invoice-output.helpers';

const ROUTE = '/sales';
// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('sale-invoice-print (A4 media audit)', () => {
  test('renders normal document sections, totals, deterministic fonts, and no controls', async ({
    page,
  }) => {
    const sale = NORMAL_SALE;
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [sale] }),
      sale.saleId,
      'a4',
      async () => {
        await assertDocumentSections(page);
        await assertScreenControlsHidden(page);
        await assertExactPrintFonts(page);
        await assertA4Totals(page, sale);
        await assertA4Output(page, 1, {
          requiredFragments: [
            sale.invoiceNumber,
            requiredValue(sale.customerName),
            'Premium Widget',
            'INV-2026-001',
          ],
        });
      },
    );
  });

  test('keeps long address and content on at least two unclipped A4 pages', async ({ page }) => {
    const sale = LONG_ADDRESS_SALE;
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [sale], longAddress: true }),
      sale.saleId,
      'a4',
      async () => {
        await assertDocumentSections(page);
        await assertA4Output(page, 2, {
          requiredFragments: [
            sale.invoiceNumber,
            requiredValue(sale.customerName),
            'Deterministic long invoice description for A4 pagination coverage.',
            LONG_DESCRIPTION_TAIL_MARKER,
          ],
          pageSpanFragments: {
            earlier: 'Deterministic long invoice description for A4 pagination coverage.',
            later: LONG_DESCRIPTION_TAIL_MARKER,
          },
        });
        await assertNoClippingOrOverlap(page);
      },
    );
  });

  test('keeps dense document panels, totals, and items apart', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [DENSE_SALE] }),
      DENSE_SALE.saleId,
      'a4',
      async () => {
        await assertDocumentSections(page);
        await assertA4Totals(page, DENSE_SALE);
        await assertA4Output(page, 1, {
          requiredFragments: [
            DENSE_SALE.invoiceNumber,
            requiredValue(DENSE_SALE.customerName),
            'Item A',
            'Item B',
            'Installation Service',
            // Proves totals render intact alongside all dense items on the same
            // printed page, not merely in the pre-pagination DOM snapshot.
            formatCurrency(DENSE_SALE.totalAmount),
            'Grand Total',
          ],
        });
        await assertNoClippingOrOverlap(page);
      },
    );
  });

  test('renders large currency values without clipping totals', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [LARGE_VALUE_SALE] }),
      LARGE_VALUE_SALE.saleId,
      'a4',
      async () => {
        await assertA4Totals(page, LARGE_VALUE_SALE);
        await assertA4Output(page, 1, {
          requiredFragments: [LARGE_VALUE_SALE.invoiceNumber, 'Bulk Equipment'],
        });
        await assertNoClippingOrOverlap(page);
      },
    );
  });

  test('renders optional fields correctly when customer is walk-in', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({
        sales: [OPTIONAL_FIELDS_SALE],
        optionalShopFields: true,
      }),
      OPTIONAL_FIELDS_SALE.saleId,
      'a4',
      async () => {
        await expect(page.locator('.invoice__customer')).toContainText('Walk-in');
        await expect(page.locator('.invoice__customer-phone')).toHaveCount(0);
        await expect(page.locator('.invoice__shop-phone, .invoice__shop-gst')).toHaveCount(0);
        await assertDocumentSections(page);
        await assertA4Totals(page, OPTIONAL_FIELDS_SALE);
        await assertA4Output(page, 1, {
          requiredFragments: [OPTIONAL_FIELDS_SALE.invoiceNumber, 'Basic Item', 'Walk-in'],
        });
      },
    );
  });

  test('renders the loading print document without document sections or controls', async ({
    page,
  }) => {
    const saleId = NORMAL_SALE.saleId;
    await withPrintState(
      page,
      createSaleInvoiceScenario({ apiState: 'loading' }),
      saleId,
      'a4',
      async () => {
        await expect(page.locator('.print-state')).toBeVisible();
        await expect(page.locator('article.invoice')).toHaveCount(0);
        await assertScreenControlsHidden(page);
      },
    );
  });

  test('renders the declared error print document without document sections or controls', async ({
    page,
  }) => {
    const saleId = NORMAL_SALE.saleId;
    const declaredError = {
      url: `http://localhost:5277/api/sales/${saleId}`,
      status: 503,
    };
    await withPrintState(
      page,
      createSaleInvoiceScenario({ apiState: 'error' }),
      saleId,
      'a4',
      async () => {
        await expect(page.locator('.print-state--error[role="alert"]')).toBeVisible();
        await expect(page.locator('article.invoice')).toHaveCount(0);
        await assertScreenControlsHidden(page);
      },
      declaredError,
    );
  });
});

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('sale-invoice-print (80mm thermal media audit)', () => {
  test('renders normal thermal document without clipping to receipt width', async ({ page }) => {
    const sale = NORMAL_SALE;
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [sale] }),
      sale.saleId,
      'thermal',
      async () => {
        await assertThermalDocumentSections(page);
        await assertScreenControlsHidden(page);
        await assertThermalTotals(page, sale);
        await assertThermalOutput(page, {
          requiredFragments: [
            sale.invoiceNumber,
            requiredValue(sale.customerName),
            'Premium Widget',
            'Grand Total',
          ],
          maxHeightMm: 350,
          expectContentFittedHeight: true,
        });
      },
    );
  });

  test('keeps long address and content within thermal receipt width', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [LONG_ADDRESS_SALE], longAddress: true }),
      LONG_ADDRESS_SALE.saleId,
      'thermal',
      async () => {
        await assertThermalDocumentSections(page);
        await assertThermalOutput(page, {
          requiredFragments: [
            LONG_ADDRESS_SALE.invoiceNumber,
            requiredValue(LONG_ADDRESS_SALE.customerName),
            'Deterministic long invoice description for A4 pagination coverage.',
          ],
          maxHeightMm: 350,
        });
        await assertNoClippingOrOverlapThermal(page);
      },
    );
  });

  test('renders dense thermal document without overflow', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [DENSE_SALE] }),
      DENSE_SALE.saleId,
      'thermal',
      async () => {
        await assertThermalDocumentSections(page);
        await assertThermalTotals(page, DENSE_SALE);
        await assertThermalOutput(page, {
          requiredFragments: [DENSE_SALE.invoiceNumber, 'Item A', 'Item B', 'Installation Service'],
          maxHeightMm: 350,
          expectContentFittedHeight: true,
        });
        await assertNoClippingOrOverlapThermal(page);
      },
    );
  });

  test('renders large values without horizontal overflow on 80mm width', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({ sales: [LARGE_VALUE_SALE] }),
      LARGE_VALUE_SALE.saleId,
      'thermal',
      async () => {
        await assertThermalDocumentSections(page);
        await assertThermalTotals(page, LARGE_VALUE_SALE);
        await assertThermalOutput(page, {
          requiredFragments: [LARGE_VALUE_SALE.invoiceNumber, 'Bulk Equipment'],
          maxHeightMm: 350,
          expectContentFittedHeight: true,
        });
        await assertNoClippingOrOverlapThermal(page);
      },
    );
  });

  test('renders optional customer and shop fields without empty rows', async ({ page }) => {
    await withPrintDocument(
      page,
      createSaleInvoiceScenario({
        sales: [OPTIONAL_FIELDS_SALE],
        optionalShopFields: true,
      }),
      OPTIONAL_FIELDS_SALE.saleId,
      'thermal',
      async () => {
        await expect(page.locator('.thermal-invoice__customer')).toContainText('Walk-in');
        await expect(
          page.locator('.thermal-invoice__shop-phone, .thermal-invoice__shop-gst'),
        ).toHaveCount(0);
        await assertThermalTotals(page, OPTIONAL_FIELDS_SALE);
        await assertThermalOutput(page, {
          requiredFragments: [OPTIONAL_FIELDS_SALE.invoiceNumber, 'Walk-in'],
          maxHeightMm: 350,
          expectContentFittedHeight: true,
        });
      },
    );
  });

  test('renders loading and error thermal documents without invoice content', async ({ page }) => {
    await withPrintState(
      page,
      createSaleInvoiceScenario({ apiState: 'loading' }),
      NORMAL_SALE.saleId,
      'thermal',
      async () => {
        await expect(page.locator('.print-state')).toBeVisible();
        await expect(page.locator('article.invoice')).toHaveCount(0);
        await assertScreenControlsHidden(page);
      },
    );

    const declaredError = {
      url: `http://localhost:5277/api/sales/${NORMAL_SALE.saleId}`,
      status: 503,
    };
    await withPrintState(
      page,
      createSaleInvoiceScenario({ apiState: 'error' }),
      NORMAL_SALE.saleId,
      'thermal',
      async () => {
        await expect(page.locator('.print-state--error[role="alert"]')).toBeVisible();
        await expect(page.locator('article.invoice')).toHaveCount(0);
        await assertScreenControlsHidden(page);
      },
      declaredError,
    );
  });
});

for (const template of ['a4', 'thermal'] as const) {
  for (const { spec, mode } of PALETTE_MODE_MATRIX) {
    test(`preserves ${template} print baseline for ${spec.id} ${mode}`, async ({ page }) => {
      await withPrintDocument(
        page,
        createSaleInvoiceScenario({ sales: [NORMAL_SALE] }),
        NORMAL_SALE.saleId,
        template,
        async () => {
          await expect(page.locator('.invoice-document')).toBeVisible();
          await selectScreenAppearance(page, APPROVED_PALETTES[4], 'light');
          await page.emulateMedia({ media: 'print' });
          await expect(page.locator('.invoice-document')).toHaveCSS('background-color', 'rgb(255, 255, 255)');
          await expect(page.locator('.invoice-document')).toHaveCSS('color', 'rgb(22, 21, 20)');
          const baseline = await printAppearance(page);
          await selectScreenAppearance(page, spec, mode);
          await page.emulateMedia({ media: 'print' });
          expect(await printAppearance(page)).toEqual(baseline);
          if (template === 'a4') {
            await assertA4Totals(page, NORMAL_SALE);
            await assertA4Output(
              page,
              1,
              { requiredFragments: [NORMAL_SALE.invoiceNumber, 'Grand Total', formatCurrency(NORMAL_SALE.totalAmount)] }
            );
          } else {
            await assertThermalTotals(page, NORMAL_SALE);
            await assertThermalOutput(page, {
              requiredFragments: [NORMAL_SALE.invoiceNumber, 'Grand Total', formatCurrency(NORMAL_SALE.totalAmount)],
              expectContentFittedHeight: true,
            });
          }
          await page.emulateMedia({ media: 'screen' });
          await assertScreenAppearance(page, spec, mode);
        },
      );
    });
  }
}

async function withPrintDocument(
  page: Page,
  scenario: SaleInvoiceScenario,
  saleId: string,
  template: 'a4' | 'thermal',
  assertion: () => Promise<void>,
  declaredError?: DeclaredError,
): Promise<void> {
  await withPrintState(page, scenario, saleId, template, assertion, declaredError);
}

async function withPrintState(
  page: Page,
  scenario: SaleInvoiceScenario,
  saleId: string,
  template: 'a4' | 'thermal',
  assertion: () => Promise<void>,
  declaredError?: DeclaredError,
): Promise<void> {
  const collector = collectBrowserFailures(page);
  try {
    const saleState: SaleInvoiceFixtureState = {
      apiState: scenario.apiState,
      sales: new Map(scenario.sales.map((sale) => [sale.saleId, sale])),
    };

    // Install shell first to setup auth and base routes
    await installShellFixture(page, scenario.shell);

    // Then override sales routes for print-specific API calls
    await page.route('http://localhost:5277/api/sales/**', (route) =>
      handleSaleRoute(route, saleState),
    );

    const templateParam = template === 'thermal' ? '?template=thermal' : '';
    await page.goto(`${ROUTE}/${saleId}/print${templateParam}`);
    await page.emulateMedia({ media: 'print', colorScheme: 'light' });
    await waitForStablePage(page);
    await assertion();
    assertOnlyDeclaredFailures(collector.failures, declaredError);
  } finally {
    collector.dispose();
  }
}

interface SaleInvoiceFixtureState {
  readonly apiState: SaleInvoiceApiState;
  readonly sales: Map<string, SaleDto>;
}

function handleSaleRoute(route: Route, state: SaleInvoiceFixtureState): Promise<void> {
  if (state.apiState === 'loading') {
    return new Promise(() => undefined);
  }
  if (state.apiState === 'error') {
    return fulfillJson(route, { title: 'Sale.LoadFailed' }, 503);
  }

  const url = new URL(route.request().url());
  const segments = url.pathname.split('/').filter(Boolean);
  const pathIndex = segments.indexOf('sales');
  if (pathIndex === -1 || pathIndex + 1 >= segments.length) {
    return fulfillJson(route, { title: 'Sale.IdRequired' }, 400);
  }

  const saleId = decodeURIComponent(segments[pathIndex + 1]);
  const sale = state.sales.get(saleId);
  return fulfillJson(route, sale ?? { title: 'Sale.NotFound' }, sale ? 200 : 404);
}

async function fulfillJson(route: Route, body: unknown, status = 200): Promise<void> {
  await route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });
}

async function assertDocumentSections(page: Page): Promise<void> {
  await expect(page.locator('article.invoice')).toBeVisible();
  await expect(page.locator('.invoice__header')).toBeVisible();
  await expect(page.locator('.invoice__customer')).toBeVisible();
  await expect(page.locator('.invoice__items')).toBeVisible();
  await expect(page.locator('.invoice__totals')).toBeVisible();
}

async function assertThermalDocumentSections(page: Page): Promise<void> {
  await expect(page.locator('article.thermal-invoice')).toBeVisible();
  await expect(page.locator('.thermal-invoice__header')).toBeVisible();
  await expect(page.locator('.thermal-invoice__item').first()).toBeVisible();
}

async function assertScreenControlsHidden(page: Page): Promise<void> {
  await expect(page.locator('.screen-controls')).toBeHidden();
}

async function assertExactPrintFonts(page: Page): Promise<void> {
  const fonts = await page.locator('article.invoice').evaluate((article) => {
    const heading = article.querySelector('h1');
    if (!heading) throw new Error('Missing document heading.');
    return { document: getComputedStyle(article).fontFamily, heading: getComputedStyle(heading).fontFamily };
  });
  expect(fonts.document).toBe('Arial, sans-serif');
  expect(fonts.heading).toBe('Georgia, "Times New Roman", serif');
}
