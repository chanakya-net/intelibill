import type { Response } from '@playwright/test';
import { expect, type Page, type Route } from '@playwright/test';
import type { SaleListItemDto } from '../../../src/app/features/sales/services/sale.models';
import { mockExternalRequests, waitForStablePage } from '../support/audit-page';

type SalesState = 'ready' | 'loading' | 'empty' | 'error';

export const LONG_SALES: readonly SaleListItemDto[] = [
  sale({
    saleId: 'sale-paid',
    invoiceNumber: 'INV-2026-VERY-LONG-REFERENCE-0000000000001',
    customerName: 'Alexandria Cassandra Long Customer Name For Responsive Sales History Audits',
    customerPhone: '+919999999999999999999',
    paymentMethod: 2,
    status: 'paid',
  }),
  sale({
    saleId: 'sale-partial',
    invoiceNumber: 'INV-2026-0002',
    paymentMethod: 4,
    status: 'partiallyPaid',
    dueAmount: 125.5,
  }),
  sale({
    saleId: 'sale-refund',
    invoiceNumber: 'INV-2026-0003',
    paymentMethod: 3,
    status: 'refunded',
    refundAmount: 40,
  }),
];

export const PAGE_TWO_SALES: readonly SaleListItemDto[] = [
  sale({
    saleId: 'sale-paid',
    invoiceNumber: 'INV-PAGE-TWO-ONLY',
    customerName: 'Page Two Customer',
    paymentMethod: 1,
    status: 'paid',
  }),
];

export const FILTERED_SALES: readonly SaleListItemDto[] = [
  sale({
    saleId: 'sale-filtered',
    invoiceNumber: 'INV-FILTERED-PAID',
    customerName: 'Filtered Paid Customer',
    paymentMethod: 1,
    status: 'paid',
  }),
];

export const SEARCH_SALES: readonly SaleListItemDto[] = [
  sale({
    saleId: 'sale-searched',
    invoiceNumber: 'INV-SEARCHED-PAID',
    customerName: 'Alexandria Search Result',
    paymentMethod: 1,
    status: 'paid',
  }),
];

export async function openSales(page: Page, state: SalesState): Promise<void> {
  await installSalesScenario(page, state);
  await visitSales(page);
}

export async function installSalesScenario(
  page: Page,
  state: SalesState,
  exportRequests: string[] = [],
  salesRequests: string[] = [],
  locale = 'en-IN',
): Promise<void> {
  await mockExternalRequests(page, { authenticated: true, locale });
  await page.route('**/api/sales?**', async (route) => {
    salesRequests.push(route.request().url());
    await fulfillSales(route, state);
  });
  await page.route('**/api/sales/sale-paid', async (route) => fulfillSaleDetail(route));
  await page.route('**/api/exports/sales?**', async (route) => {
    exportRequests.push(route.request().url());
    await route.fulfill({
      status: 200,
      contentType: 'application/pdf',
      headers: { 'content-disposition': 'attachment; filename="sales.pdf"' },
      body: 'audit export',
    });
  });
}

export async function visitSales(page: Page): Promise<void> {
  await page.goto('/sales');
  await waitForStablePage(page);
  await expect(page.locator('.sales-ledger-page')).toBeVisible();
}

export async function installLongLedger(page: Page): Promise<void> {
  await installSalesScenario(page, 'ready');
  await page.route('**/api/sales?**', async (route) => {
    if (new URL(route.request().url()).searchParams.get('page') === '2') {
      await route.fallback();
      return;
    }

    await route.fulfill({
      json: {
        items: Array.from({ length: 20 }, (_, index) => sale({
          saleId: `sale-scroll-${index}`,
          invoiceNumber: `INV-SCROLL-${index}`,
          status: 'paid',
        })),
        totalCount: 60,
        pageNumber: 1,
        pageSize: 20,
        summary: { periodSales: 123456.78, invoiceCount: 60, refundAmount: 0 },
      },
    });
  });
}

async function fulfillSales(route: Route, state: SalesState): Promise<void> {
  if (state === 'loading') {
    await new Promise((resolve) => setTimeout(resolve, 1_000));
  }

  if (state === 'error') {
    await route.fulfill({
      status: 503,
      contentType: 'application/json',
      body: JSON.stringify({ detail: 'Unable to load sales.' }),
    });
    return;
  }

  const requestUrl = new URL(route.request().url());
  const pageNumber = Number(requestUrl.searchParams.get('page') ?? '1');
  const pageSize = Number(requestUrl.searchParams.get('pageSize') ?? '20');
  const items = getSalesItems(state, requestUrl, pageNumber);
  await route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      items,
      totalCount: state === 'empty' ? 0 : 60,
      pageNumber,
      pageSize,
      summary: { periodSales: 123456.78, invoiceCount: items.length, refundAmount: 40 },
    }),
  });
}

function getSalesItems(
  state: SalesState,
  requestUrl: URL,
  pageNumber: number,
): readonly SaleListItemDto[] {
  if (state === 'empty') return [];
  if (requestUrl.searchParams.get('search') === 'Alexandria') return SEARCH_SALES;
  if (requestUrl.searchParams.get('status') === 'paid') return FILTERED_SALES;
  return pageNumber === 2 ? PAGE_TWO_SALES : LONG_SALES;
}

async function fulfillSaleDetail(route: Route): Promise<void> {
  await route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      ...LONG_SALES[0],
      creditNoteAppliedAmount: 0,
      items: [],
      returns: [],
      warnings: [],
    }),
  });
}

export async function assertNoPageOverflow(page: Page): Promise<void> {
  const dimensions = await page.evaluate(() => ({
    body: document.body.scrollWidth,
    document: document.documentElement.scrollWidth,
    viewport: window.innerWidth,
  }));
  expect(dimensions.body).toBeLessThanOrEqual(dimensions.viewport + 5);
  expect(dimensions.document).toBeLessThanOrEqual(dimensions.viewport + 5);
}

export async function assertSalesControlsFit(page: Page): Promise<void> {
  const clippedControls = await page
    .locator('.status-filter, .search-actions, .inline-export, .pagination-bar')
    .evaluateAll((elements) =>
      elements
        .map((element) => element.getBoundingClientRect())
        .filter((bounds) => bounds.left < 0 || bounds.right > window.innerWidth),
    );
  expect(clippedControls).toHaveLength(0);
}

export function waitForSalesResponse(
  page: Page,
  expected: Record<string, string | null>,
): Promise<Response> {
  return page.waitForResponse((response) => {
    const url = new URL(response.url());
    return (
      url.pathname === '/api/sales' &&
      Object.entries(expected).every(([key, value]) => url.searchParams.get(key) === value)
    );
  });
}

function sale(
  overrides: Partial<SaleListItemDto> & Pick<SaleListItemDto, 'saleId' | 'invoiceNumber'>,
): SaleListItemDto {
  const { saleId, invoiceNumber, ...saleOverrides } = overrides;
  return {
    saleId,
    invoiceNumber,
    customerId: null,
    paymentMethod: 1,
    soldAt: '2026-05-27T10:00:00.000Z',
    paidAmount: 1000,
    dueAmount: 0,
    totalBeforeDiscount: 1000,
    totalDiscountAmount: 0,
    totalAmount: 1000,
    totalTaxAmount: 152.54,
    customerName: 'Walk-in customer',
    customerPhone: null,
    itemCount: 3,
    returnNumbers: ['RETURN-00000000000001'],
    status: 'paid',
    refundAmount: 0,
    dueReductionAmount: 0,
    creditNoteAppliedAmount: 0,
    ...saleOverrides,
  };
}
