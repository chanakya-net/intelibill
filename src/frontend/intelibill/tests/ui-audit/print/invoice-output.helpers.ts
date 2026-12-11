import { expect, type Locator, type Page } from '@playwright/test';
import { assertNoUnexpectedBrowserFailures, type BrowserFailure } from '../support/audit-page';
import type { SaleDto } from '../../../src/app/features/sales/services/sale.models';
import { parsePdfPages, extractMediaBoxesPt, type PdfPageArtifact, normalizePdfText } from './invoice-pdf.parser';

const PT_PER_MM = 72 / 25.4;
const A4_WIDTH_PT = 210 * PT_PER_MM;
const A4_HEIGHT_PT = 297 * PT_PER_MM;
const THERMAL_WIDTH_PT = 80 * PT_PER_MM;
const PDF_DIMENSION_TOLERANCE_PT = 2;

interface A4OutputExpectation {
  readonly requiredFragments?: readonly string[];
  /**
   * Proves content genuinely spans pages instead of the aggregate-fragment
   * check merely finding `earlier` near the top of the joined text. Asserts
   * `earlier` is found on a strictly earlier printed page than `later`.
   */
  readonly pageSpanFragments?: { readonly earlier: string; readonly later: string };
}

interface ThermalOutputExpectation {
  readonly requiredFragments?: readonly string[];
  readonly maxHeightMm?: number;
  /**
   * When true, asserts the printed page is sized to the actual rendered
   * content height (a short, content-fitted receipt) rather than a fixed
   * full-length page with a blank tail. Only valid for content short enough
   * to fit on a single content-fitted page (see THERMAL_MAX_SINGLE_PAGE_HEIGHT_MM
   * in sale-invoice-thermal.component.ts) — long content instead paginates.
   */
  readonly expectContentFittedHeight?: boolean;
}

const THERMAL_CONTENT_HEIGHT_TOLERANCE_MM = 6;

export async function assertA4Output(
  page: Page,
  minimumPages: number,
  expectation: A4OutputExpectation = {},
): Promise<void> {
  const printStyles = await page.locator('article.invoice').evaluate((article) => {
    const targets = [
      article.querySelector('.invoice__header'),
      article.querySelector('.invoice__customer'),
      article.querySelector('.invoice__items'),
      article.querySelector('.invoice__totals'),
    ];
    const pageRule = Array.from(document.styleSheets)
      .flatMap((sheet) => {
        try {
          return Array.from(sheet.cssRules);
        } catch {
          return [];
        }
      })
      .find((rule) => rule.cssText.includes('@page'));
    return {
      breaks: targets.map((target) => {
        if (!target) throw new Error('Missing print section.');
        return getComputedStyle(target).breakInside;
      }),
      pageRule: pageRule?.cssText ?? '',
    };
  });
  expect(printStyles.breaks).toEqual(['avoid', 'avoid', 'avoid', 'avoid']);
  expect(printStyles.pageRule.toLowerCase()).toContain('size: a4');

  const pdf = await page.pdf({ preferCSSPageSize: true, printBackground: true });
  const printedPages = parsePdfPages(pdf.toString('latin1'));
  expect(printedPages.length).toBeGreaterThanOrEqual(minimumPages);
  for (const pageArtifact of printedPages) {
    expect(pageArtifact.text.trim()).not.toEqual('');
    const { width: pageWidth, height: pageHeight } = pageArtifact;
    expect(pageWidth).toBeGreaterThanOrEqual(A4_WIDTH_PT - PDF_DIMENSION_TOLERANCE_PT);
    expect(pageWidth).toBeLessThanOrEqual(A4_WIDTH_PT + PDF_DIMENSION_TOLERANCE_PT);
    expect(pageHeight).toBeGreaterThanOrEqual(A4_HEIGHT_PT - PDF_DIMENSION_TOLERANCE_PT);
    expect(pageHeight).toBeLessThanOrEqual(A4_HEIGHT_PT + PDF_DIMENSION_TOLERANCE_PT);
  }

  if ((expectation.requiredFragments?.length ?? 0) > 0) {
    assertPdfFragmentsExist(printedPages, expectation.requiredFragments ?? []);
  }

  if (expectation.pageSpanFragments) {
    assertPdfFragmentSpansPages(
      printedPages,
      expectation.pageSpanFragments.earlier,
      expectation.pageSpanFragments.later,
    );
  }

  const mediaBoxes = extractMediaBoxesPt(pdf.toString('latin1'));
  expect(mediaBoxes.length).toBeGreaterThan(0);
  for (const box of mediaBoxes) {
    expect(box.width).toBeGreaterThanOrEqual(A4_WIDTH_PT - PDF_DIMENSION_TOLERANCE_PT);
    expect(box.width).toBeLessThanOrEqual(A4_WIDTH_PT + PDF_DIMENSION_TOLERANCE_PT);
    expect(box.height).toBeGreaterThanOrEqual(A4_HEIGHT_PT - PDF_DIMENSION_TOLERANCE_PT);
    expect(box.height).toBeLessThanOrEqual(A4_HEIGHT_PT + PDF_DIMENSION_TOLERANCE_PT);
  }
}

export async function assertThermalOutput(
  page: Page,
  expectation: ThermalOutputExpectation = {},
): Promise<void> {
  const thermalArticle = page.locator('article.thermal-invoice');
  await expect(thermalArticle).toBeVisible();

  const output = await thermalArticle.evaluate((article) => {
    const style = getComputedStyle(article);
    const pageRule = Array.from(document.styleSheets)
      .flatMap((sheet) => {
        try {
          return Array.from(sheet.cssRules);
        } catch {
          return [];
        }
      })
      .find((rule) => rule.cssText.includes('@page'));
    return {
      width: parseFloat(style.width),
      font: style.fontFamily,
      overflow: article.scrollWidth > article.clientWidth,
      pageRule: pageRule?.cssText ?? '',
      contentHeightPx: article.scrollHeight,
    };
  });

  const mmWidth = (output.width / 96) * 25.4;
  expect(mmWidth).toBeLessThanOrEqual(80);
  expect(output.font).toContain('Courier New');
  expect(output.overflow).toBe(false);
  expect(output.pageRule.toLowerCase()).toContain('80mm');
  const contentHeightMm = (output.contentHeightPx / 96) * 25.4;

  // Generate the actual thermal print artifact and prove the printer-selected
  // width comes from the 80mm @page CSS rule, not an assumption about the DOM.
  const pdf = await page.pdf({ preferCSSPageSize: true, printBackground: true });
  const printedPages = parsePdfPages(pdf.toString('latin1'));
  const mediaBoxes = extractMediaBoxesPt(pdf.toString('latin1'));
  expect(mediaBoxes.length).toBeGreaterThan(0);
  for (const box of mediaBoxes) {
    expect(box.width).toBeGreaterThanOrEqual(THERMAL_WIDTH_PT - PDF_DIMENSION_TOLERANCE_PT);
    expect(box.width).toBeLessThanOrEqual(THERMAL_WIDTH_PT + PDF_DIMENSION_TOLERANCE_PT);
    if (expectation.maxHeightMm) {
      expect(box.height).toBeLessThanOrEqual(expectation.maxHeightMm * PT_PER_MM);
    }
  }

  if (expectation.expectContentFittedHeight) {
    // Proves the printed page is sized to actual content, not a fixed
    // full-length page — a regression to a fixed 297mm (or larger) page would
    // leave a blank tail far outside this tolerance band.
    expect(printedPages.length).toBe(1);
    expect(mediaBoxes.length).toBe(1);
    const pageHeightMm = mediaBoxes[0].height / PT_PER_MM;
    expect(pageHeightMm).toBeGreaterThanOrEqual(
      contentHeightMm - THERMAL_CONTENT_HEIGHT_TOLERANCE_MM,
    );
    expect(pageHeightMm).toBeLessThanOrEqual(contentHeightMm + THERMAL_CONTENT_HEIGHT_TOLERANCE_MM);
  }

  expect(printedPages.length).toBeGreaterThanOrEqual(1);
  for (const pageArtifact of printedPages) {
    expect(pageArtifact.text.trim()).not.toEqual('');
    if (expectation.maxHeightMm) {
      expect(pageArtifact.height).toBeLessThanOrEqual(expectation.maxHeightMm * PT_PER_MM);
    }
  }

  if ((expectation.requiredFragments?.length ?? 0) > 0) {
    assertPdfFragmentsExist(printedPages, expectation.requiredFragments ?? []);
  }
}

function assertPdfFragmentsExist(
  printedPages: readonly PdfPageArtifact[],
  requiredFragments: readonly string[],
): void {
  const pdfText = normalizePdfText(printedPages.map((page) => page.text).join(' '));
  for (const rawFragment of requiredFragments) {
    const normalized = normalizePdfText(rawFragment);
    expect(pdfText).toContain(normalized);
  }
}

function assertPdfFragmentSpansPages(
  printedPages: readonly PdfPageArtifact[],
  earlierFragment: string,
  laterFragment: string,
): void {
  const normalizedEarlier = normalizePdfText(earlierFragment);
  const normalizedLater = normalizePdfText(laterFragment);
  const earlierPageIndex = printedPages.findIndex((pageArtifact) =>
    normalizePdfText(pageArtifact.text).includes(normalizedEarlier),
  );
  const laterPageIndex = printedPages.findIndex((pageArtifact) =>
    normalizePdfText(pageArtifact.text).includes(normalizedLater),
  );
  expect(
    earlierPageIndex,
    'earlier fragment must be present on a printed page',
  ).toBeGreaterThanOrEqual(0);
  expect(laterPageIndex, 'later fragment must be present on a printed page').toBeGreaterThanOrEqual(
    0,
  );
  expect(
    laterPageIndex,
    'later fragment must land on a strictly later page than the earlier fragment, proving content is not cropped mid-pagination',
  ).toBeGreaterThan(earlierPageIndex);
}

export function formatCurrency(value: number): string {
  return `₹${value.toLocaleString('en-IN', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  })}`;
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function exactText(value: string): RegExp {
  return new RegExp(`^\\s*${escapeRegExp(value)}\\s*$`);
}

export async function assertA4Totals(page: Page, sale: SaleDto): Promise<void> {
  await assertTotalsRow(
    page.locator('.invoice__totals-row'),
    '.invoice__totals-label',
    '.invoice__totals-value',
    'Subtotal (Before Discount)',
    formatCurrency(sale.totalBeforeDiscount),
  );
  await assertTotalsRow(
    page.locator('.invoice__totals-row'),
    '.invoice__totals-label',
    '.invoice__totals-value',
    'Discount (incl. tax)',
    `-${formatCurrency(sale.totalDiscountAmount)}`,
  );
  await assertTotalsRow(
    page.locator('.invoice__totals-row'),
    '.invoice__totals-label',
    '.invoice__totals-value',
    'Tax',
    formatCurrency(sale.totalTaxAmount),
  );
  await assertTotalsRow(
    page.locator('.invoice__totals-row'),
    '.invoice__totals-label',
    '.invoice__totals-value',
    'Grand Total',
    formatCurrency(sale.totalAmount),
  );
}

export async function assertThermalTotals(page: Page, sale: SaleDto): Promise<void> {
  await assertTotalsRow(
    page.locator('.thermal-invoice__summary-row'),
    'span >> nth=0',
    'span >> nth=1',
    'Subtotal (Before Discount)',
    formatCurrency(sale.totalBeforeDiscount),
  );
  await assertTotalsRow(
    page.locator('.thermal-invoice__summary-row'),
    'span >> nth=0',
    'span >> nth=1',
    'Discount (incl. tax)',
    `-${formatCurrency(sale.totalDiscountAmount)}`,
  );
  await assertTotalsRow(
    page.locator('.thermal-invoice__summary-row'),
    'span >> nth=0',
    'span >> nth=1',
    'Tax',
    formatCurrency(sale.totalTaxAmount),
  );
  await assertTotalsRow(
    page.locator('.thermal-invoice__summary-row'),
    'span >> nth=0',
    'span >> nth=1',
    'Grand Total',
    formatCurrency(sale.totalAmount),
  );
}

async function assertTotalsRow(
  rows: Locator,
  labelSelector: string,
  valueSelector: string,
  label: string,
  expectedValue: string,
): Promise<void> {
  const row = rows.filter({
    has: rows.page().locator(labelSelector, { hasText: exactText(label) }),
  });
  await expect(row.locator(valueSelector)).toHaveText(expectedValue);
}

export async function assertNoClippingOrOverlap(page: Page): Promise<void> {
  const result = await page.locator('article.invoice').evaluate((article) => {
    const elements = Array.from(
      article.querySelectorAll<HTMLElement>(
        '.invoice__header, .invoice__customer, .invoice__items, .invoice__totals',
      ),
    );
    const boxes = elements.map((element) => ({
      name: element.className,
      rect: element.getBoundingClientRect(),
      clipped:
        element.scrollHeight > element.clientHeight || element.scrollWidth > element.clientWidth,
    }));
    const overlap = boxes.some((box, index) =>
      boxes
        .slice(index + 1)
        .some(
          (other) =>
            box.rect.bottom > other.rect.top &&
            box.rect.top < other.rect.bottom &&
            box.rect.right > other.rect.left &&
            box.rect.left < other.rect.right,
        ),
    );
    return { clipped: boxes.filter((box) => box.clipped).map((box) => box.name), overlap };
  });
  expect(result.clipped).toEqual([]);
  expect(result.overlap).toBe(false);
}

export async function assertNoClippingOrOverlapThermal(page: Page): Promise<void> {
  const result = await page.locator('article.thermal-invoice').evaluate((article) => {
    const elements = Array.from(
      article.querySelectorAll<HTMLElement>(
        '.thermal-invoice__header, .thermal-invoice__item, .thermal-invoice__totals',
      ),
    );
    const boxes = elements.map((element) => ({
      name: element.className,
      rect: element.getBoundingClientRect(),
      clipped:
        element.scrollHeight > element.clientHeight || element.scrollWidth > element.clientWidth,
    }));
    const horizontalOverflow = boxes
      .filter((box) => box.rect.width > article.clientWidth + 0.5)
      .map((box) => ({ name: box.name, width: box.rect.width }));
    return {
      clipped: boxes.filter((box) => box.clipped).map((box) => box.name),
      horizontalOverflow,
    };
  });
  expect(result.clipped).toEqual([]);
  expect(result.horizontalOverflow).toEqual([]);
}

export interface DeclaredError {
  readonly url: string;
  readonly status: number;
}

export function assertOnlyDeclaredFailures(
  failures: readonly BrowserFailure[],
  declaredError?: DeclaredError,
): void {
  if (!declaredError) {
    assertNoUnexpectedBrowserFailures(failures);
    return;
  }
  expect(failures).toContainEqual({
    kind: 'response',
    message: `HTTP ${declaredError.status}`,
    url: declaredError.url,
  });
  const unexpected = failures.filter((failure) => !isDeclaredFailure(failure, declaredError));
  assertNoUnexpectedBrowserFailures(unexpected);
}

function isDeclaredFailure(
  failure: BrowserFailure,
  declaredError: DeclaredError,
): boolean {
  if (failure.kind === 'response')
    return failure.url === declaredError.url && failure.message === `HTTP ${declaredError.status}`;
  if (failure.kind === 'console')
    return failure.message.includes(`status of ${declaredError.status}`);
  return (
    failure.kind === 'request' &&
    failure.message === 'net::ERR_ABORTED' &&
    failure.url?.includes('/api/shops/') === true
  );
}
