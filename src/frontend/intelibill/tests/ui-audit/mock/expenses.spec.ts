import { expect, test, type Page } from '@playwright/test';

import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  mockExternalRequests,
  waitForStablePage,
} from '../support/audit-page';
import { chooseStatusFilter } from './filter.helpers';

interface MockExpense {
  readonly id: string;
  readonly amount: number;
  readonly categoryName: string;
  readonly paidTo: string;
  readonly expenseDate: string;
  readonly isVoided: boolean;
  readonly description?: string | null;
  readonly createdAt?: string;
}

const EXPENSES: readonly MockExpense[] = [
  {
    id: 'expense-rent',
    amount: 25000,
    categoryName: 'Office Rent',
    paidTo: 'Bengaluru Property Holdings',
    expenseDate: '2026-07-20',
    isVoided: false,
  },
  {
    id: 'expense-utilities',
    amount: 1875.5,
    categoryName: 'Utilities',
    paidTo: 'BESCOM',
    expenseDate: '2026-07-18',
    isVoided: true,
  },
  {
    id: 'expense-supplies',
    amount: 760.25,
    categoryName: 'Office Supplies',
    paidTo: 'Long Name Stationery and Office Supplies Cooperative',
    expenseDate: '2026-07-15',
    isVoided: false,
  },
];

const DETAIL = {
  ...EXPENSES[0],
  shopId: 'ui-audit-shop',
  categoryId: 'category-rent',
  description: 'Monthly office rent',
  actorUserId: 'ui-audit-owner',
  originalExpenseId: null,
  createdAt: '2026-07-20T09:30:00Z',
};

const LOCALE_EXPECTATIONS = {
  'bn-IN': 'এই খরচটি রেকর্ড বা সংশোধন করা যায়নি। অনুগ্রহ করে আবার চেষ্টা করুন।',
  'en-IN': 'Unable to record or correct this expense. Please try again.',
  'gu-IN': 'આ ખર્ચ નોંધવામાં અથવા સુધારવામાં અસમર્થ. કૃપા કરીને ફરી પ્રયાસ કરો.',
  'hi-IN': 'इस खर्च को दर्ज या सुधारने में असमर्थ। कृपया पुनः प्रयास करें।',
  'kn-IN': 'ಈ ವೆಚ್ಚವನ್ನು ದಾಖಲಿಸಲು ಅಥವಾ ಸರಿಪಡಿಸಲು ಸಾಧ್ಯವಾಗಲಿಲ್ಲ. ದಯವಿಟ್ಟು ಮತ್ತೆ ಪ್ರಯತ್ನಿಸಿ.',
  'ml-IN': 'ഈ ചെലവ് രേഖപ്പെടുത്താനോ തിരുത്താനോ കഴിഞ്ഞില്ല. ദയവായി വീണ്ടും ശ്രമിക്കുക.',
  'mr-IN': 'हा खर्च नोंदवता किंवा दुरुस्त करता आला नाही. कृपया पुन्हा प्रयत्न करा.',
  'ta-IN': 'இந்தச் செலவை பதிவு செய்யவோ திருத்தவோ முடியவில்லை. மீண்டும் முயற்சிக்கவும்.',
  'te-IN': 'ఈ ఖర్చును నమోదు చేయడం లేదా సరిచేయడం సాధ్యపడలేదు. దయచేసి మళ్లీ ప్రయత్నించండి.',
} as const;

test.describe('expenses', () => {
  test('fills the available desktop height with expense rows', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop');
    await openExpenses(page, {
      items: Array.from({ length: 24 }, (_, index) => ({
        ...EXPENSES[index % EXPENSES.length],
        id: `expense-layout-${index}`,
      })),
    });
    const viewport = page.locator('.expenses-page .ib-table-viewport:visible');
    await expect(viewport.locator('tbody tr')).toHaveCount(20);
    const layout = await viewport.evaluate((region) => {
      const bounds = region.getBoundingClientRect();
      const headingBottom = region.querySelector('thead')?.getBoundingClientRect().bottom ?? bounds.top;
      const fullyVisibleRows = [...region.querySelectorAll('tbody tr')].filter((row) => {
        const { top, bottom } = row.getBoundingClientRect();
        return top >= headingBottom - 1 && bottom <= bounds.bottom;
      }).length;
      const pagerBottom = document.querySelector('.expenses-page ib-pagination')?.getBoundingClientRect().bottom ?? 0;
      return { fullyVisibleRows, unusedHeight: window.innerHeight - pagerBottom };
    });
    expect(layout.fullyVisibleRows).toBeGreaterThanOrEqual(3);
    expect(layout.unusedHeight).toBeLessThan(90);
  });

  test('renders desktop table, mobile cards, filters, and status values', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page);
    try {
      await openExpenses(page);
      const isMobileProject = testInfo.project.name === 'chromium-mobile';
      if (!isMobileProject) {
        await expect(page.locator('.desktop-table')).toBeVisible();
        await expect(page.locator('tbody tr')).toHaveCount(3);
        await expect(page.locator('tbody')).toContainText('Office Rent');
        await expect(page.locator('tbody')).toContainText('Active');
        await expect(page.locator('tbody')).toContainText('Voided');
      } else {
        await expect(page.locator('.mobile-grid-container')).toBeVisible();
        await expect(page.locator('.expense-card')).toHaveCount(3);
      }

      const search = page.locator('input[placeholder="Search expenses..."]');
      await search.fill('utilities');
      const resultRows = isMobileProject
        ? page.locator('.expense-card')
        : page.locator('.desktop-table tbody tr');
      await expect(resultRows).toHaveCount(1);
      await expect(resultRows).toContainText('Utilities');
      await search.fill('');
      await expect(resultRows).toHaveCount(3);
      await chooseStatusFilter(page, 'expenses-status-filter', 'Voided');
      await expect(resultRows).toHaveCount(1);
      await expect(resultRows).toContainText('Utilities');
      await expect(resultRows).not.toContainText('Office Rent');

      if (isMobileProject) {
        await expect(page.locator('.expense-card')).toContainText('Voided');
        await assertNoHorizontalOverflow(page);
      }
      assertNoUnexpectedBrowserFailures(
        collector.failures.filter(
          (failure) =>
            !(
              failure.kind === 'request' &&
              failure.message === 'net::ERR_ABORTED' &&
              failure.url?.includes('/api/expenses')
            ),
        ),
      );
    } finally {
      collector.dispose();
    }
  });

  test('filters the complete dataset and preserves query through correction page recovery', async ({
    page,
  }, testInfo) => {
    const requests: URL[] = [];
    const items: MockExpense[] = Array.from({ length: 25 }, (_, i) => ({
      id: `expense-${String(i).padStart(2, '0')}`,
      amount: 100,
      categoryName: 'Office Rent',
      paidTo: i < 21 ? `Needle Vendor ${i}` : `Other Vendor ${i}`,
      expenseDate: '2026-07-20',
      isVoided: false,
    }));
    items.push({
      ...items[0],
      id: 'expense-archived',
      paidTo: 'Needle Archived',
      expenseDate: '2026-07-01',
      isVoided: true,
    });
    await openExpenses(page, { items, onListRequest: (url) => requests.push(url) });
    const mobile = testInfo.project.name === 'chromium-mobile';
    const rows = mobile ? page.locator('.expense-card') : page.locator('.desktop-table tbody tr');
    const chooseStatus = async (name: string) => {
      await chooseStatusFilter(page, 'expenses-status-filter', name);
    };
    const summary = (label: string) =>
      page
        .locator('.summary-grid .ib-kpi')
        .filter({ has: page.locator('.ib-kpi__label', { hasText: label }) })
        .locator('.ib-kpi__value');
    await expect(rows).toHaveCount(20);
    await expect(rows.filter({ hasText: 'Needle Archived' })).toHaveCount(0);
    await chooseStatus('Voided');
    await expect(rows).toHaveCount(1);
    await expect(rows).toContainText('Needle Archived');
    await expect(summary('Matching expenses')).toHaveText('1');
    await expect(summary('Active amount (this page)')).toContainText('0.00');
    await chooseStatus('Active');
    const search = page.locator('input[placeholder="Search expenses..."]');
    await search.fill('Needle');
    await expect(summary('Matching expenses')).toHaveText('21');
    await expect(rows).toHaveCount(20);
    await page
      .locator('.ib-pagination__controls button')
      .last()
      .click({ timeout: 3000 });
    await expect(rows).toHaveCount(1);
    expect(requests.at(-1)?.searchParams.get('page')).toBe('2');
    await rows.first().getByRole('button').click();
    const correct = page.locator('.cdk-overlay-pane.correct-expense-dialog [role="dialog"]');
    await expect(correct).toBeVisible();
    await correct.locator('input[formcontrolname="paidTo"]').fill('Different Vendor');
    await correct.getByRole('button', { name: 'Correct Expense' }).click();
    await expect(correct).toBeHidden();
    await expect(summary('Matching expenses')).toHaveText('20');
    await expect(rows).toHaveCount(20);
    expect(requests.slice(-2).map((url) => url.searchParams.get('page'))).toEqual(['2', '1']);
    for (const url of requests.slice(-2)) {
      expect(url.searchParams.get('status')).toBe('active');
      expect(url.searchParams.get('search')).toBe('Needle');
      expect(url.searchParams.get('pageSize')).toBe('20');
    }
    await chooseStatus('Voided');
    await expect(rows).toHaveCount(2);
    expect(requests.at(-1)?.searchParams.get('page')).toBe('1');
    await search.fill('no-such-match');
    await expect(
      page.locator('.empty-state, .mobile-empty-state').filter({ visible: true }),
    ).toBeVisible();
    await expect(summary('Matching expenses')).toHaveText('0');
    await expect(page.locator('.error')).toBeHidden();
    await page.route('**/api/expenses?**', (route) =>
      route.fulfill({
        status: 503,
        contentType: 'application/json',
        body: JSON.stringify({ detail: 'List unavailable' }),
      }),
    );
    await search.fill('unavailable');
    await expect(page.getByRole('alert')).toHaveText('List unavailable');
    await expect(page.locator('.empty-state')).toBeHidden();
    await expect(page.locator('.summary-grid')).toBeHidden();
  });

  test('renders loading, error, and empty list states', async ({ page }) => {
    await openExpenses(page, { state: 'loading' });
    await expect(page.locator('ib-card[aria-busy="true"] .expenses-page__skeletons')).toBeVisible();

    await openExpenses(page, { state: 'error' });
    await expect(page.locator('.error')).toContainText('Unable to load expenses right now.');
    await expect(page.locator('app-expenses-table')).toBeHidden();
    await expect(page.locator('.empty-state')).toBeHidden();
    await expect(page.locator('app-expenses-filter-bar')).toBeVisible();

    await page.setViewportSize({ width: 1440, height: 900 });
    await openExpenses(page, { state: 'empty' });
    await expect(page.locator('.empty-state')).toBeVisible();
    await expect(page.locator('.empty-state .ib-empty__title')).toHaveText('No expenses found');
  });

  test('records an operating expense with an external reverse-charge self-invoice', async ({ page }) => {
    await openExpenses(page);
    await page.getByRole('button', { name: 'Record Expense' }).click();
    const record = page.getByRole('dialog', { name: 'Record Expense' });
    await fillExpenseForm(page, record, 'Travel');
    await record.getByTestId('expense-treatment').selectOption('Operating');
    await record.getByRole('checkbox', { name: 'Add GST bill details' }).check();
    await record.getByLabel('Supplier name', { exact: true }).fill('Manual supplier');
    await record.getByRole('combobox', { name: 'State', exact: true }).selectOption('29');
    await record.getByLabel('Supplier document number', { exact: true }).fill('EXP-017');
    await record.getByLabel('Document date', { exact: true }).fill('2026-07-01');
    await record.getByLabel('HSN/SAC', { exact: true }).fill('998313');
    await record.getByLabel('Taxable Value', { exact: true }).fill('1250');
    await record.getByLabel('Purchase GST rate (%)', { exact: true }).fill('18');
    await record.getByRole('checkbox', { name: 'Reverse charge applies' }).check();
    await record.getByLabel('External self-invoice number').fill('SELF-017');
    await expect(record.getByText('Calculated expense amount')).toBeVisible();
    const write = page.waitForRequest((request) => request.method() === 'POST' && request.url().endsWith('/api/expenses'));
    await record.getByRole('button', { name: 'Record Expense' }).click();
    const request = (await write).postDataJSON();
    expect(request).toMatchObject({
      treatment: 'Operating',
      amount: 1250,
      gst: {
        supplierName: 'Manual supplier',
        supplierStateCode: '29',
        billNumber: 'EXP-017',
        reverseCharge: true,
        taxableValue: 1250,
        ratePercent: 18,
        externalSelfInvoiceNumber: 'SELF-017',
      },
    });
    expect(request.operationKey).toBeTruthy();
    await expect(record).toBeHidden();
  });

  test('validates, records, and corrects expenses with translated overlay values', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await openExpenses(page, {});
      await page.setViewportSize({ width: 1440, height: 900 });
      await page.getByRole('button', { name: 'Record Expense' }).click();
      const record = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
      await expect(record).toBeVisible();
      await assertOverlayFits(page, record);
      await record.getByRole('button', { name: 'Record Expense' }).click();
      await expect(record.locator('.field-error')).toHaveCount(3);
      await expect(record.locator('input[formcontrolname="paidTo"]')).toHaveAttribute(
        'aria-invalid',
        'true',
      );

      await fillExpenseForm(page, record, 'Travel');
      await record.getByRole('button', { name: 'Record Expense' }).click();
      await expect(record).toBeHidden();
      await expect(page.locator('.desktop-table tbody')).toContainText('Travel');

      await page
        .locator('.desktop-table tbody tr')
        .filter({ hasText: 'Office Rent' })
        .getByRole('button')
        .click();
      const correct = page.locator('.cdk-overlay-pane.correct-expense-dialog [role="dialog"]');
      await expect(correct).toBeVisible();
      await expect(correct.locator('input[formcontrolname="paidTo"]')).toHaveValue(
        'Bengaluru Property Holdings',
      );
      await assertOverlayFits(page, correct);
      await correct.locator('input[formcontrolname="paidTo"]').fill('Updated Property Holdings');
      await correct.getByRole('button', { name: 'Correct Expense' }).click();
      await expect(correct).toBeHidden();
      await expect(page.locator('.desktop-table tbody')).toContainText('Updated Property Holdings');
      assertNoUnexpectedBrowserFailures(
        collector.failures.filter(
          (failure) =>
            !(
              failure.kind === 'request' &&
              failure.message === 'net::ERR_ABORTED' &&
              failure.url?.includes('/api/expenses')
            ),
        ),
      );
    } finally {
      collector.dispose();
    }
  });

  test('asserts translated field labels, status values, and validation text in locales', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page);
    try {
      const isMobileProject = testInfo.project.name === 'chromium-mobile';
      const locale = 'hi-IN';
      const localeExpectations = {
        'hi-IN': {
          categoryLabel: 'श्रेणी',
          statusActive: 'सक्रिय',
          statusVoided: 'रद्द',
          recordButton: 'खर्च दर्ज करें',
          validationRequired: 'यह फ़ील्ड आवश्यक है',
        },
      } as Record<string, Record<string, string>>;
      const expected = localeExpectations[locale] || localeExpectations['en-IN'];

      await openExpenses(page, { locale });
      await page.setViewportSize(
        isMobileProject ? { width: 375, height: 667 } : { width: 1440, height: 900 },
      );

      // Check table/card headers and status labels are translated
      if (!isMobileProject) {
        const headerLocator = page.locator('.desktop-table thead');
        await expect(headerLocator).toContainText(expected.categoryLabel);
        const statusCells = page.locator('.desktop-table tbody').getByText(expected.statusActive);
        await expect(statusCells.first()).toBeVisible();
        const voidedCells = page.locator('.desktop-table tbody').getByText(expected.statusVoided);
        await expect(voidedCells.first()).toBeVisible();
      } else {
        const activeCard = page.locator('.expense-card').filter({ hasText: expected.statusActive });
        await expect(activeCard.first().locator('.status-badge')).toHaveText(expected.statusActive);
        await expect(activeCard.first().locator('.expense-card__actions')).toContainText('सुधारें');
      }

      // Open record overlay and assert translated button label and validation text
      await page.getByRole('button', { name: expected.recordButton }).click();
      const record = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
      await expect(record).toBeVisible();
      await record.getByRole('button', { name: expected.recordButton }).click();
      await expect(record.locator('.field-error').first()).toContainText(
        expected.validationRequired,
      );

      assertNoUnexpectedBrowserFailures(
        collector.failures.filter(
          (failure) =>
            !(
              failure.kind === 'request' &&
              failure.message === 'net::ERR_ABORTED' &&
              failure.url?.includes('/api/expenses')
            ),
        ),
      );
    } finally {
      collector.dispose();
    }
  });

  test('resolves fallback feedback for record and correction overlays in every locale', async ({
    page,
  }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'locale feedback matrix');
    for (const [locale, expectedError] of Object.entries(LOCALE_EXPECTATIONS)) {
      await openExpenses(page, { locale, postError: 'expenses.errors.unexpected' });
      await page.setViewportSize({ width: 1440, height: 900 });

      await page.locator('.expenses-page ib-page-header button.ib-btn--primary').click();
      const record = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
      await fillExpenseForm(page, record, 'Travel');
      await record.locator('button[type="submit"]').click();
      await expect(record).toBeVisible();
      await expect(record.locator('.error-message')).toHaveText(expectedError);
      await record.locator('.ib-modal__header button').click();

      await page.locator('.desktop-table tbody tr').first().getByRole('button').click();
      const correct = page.locator('.cdk-overlay-pane.correct-expense-dialog [role="dialog"]');
      await correct.locator('input[formcontrolname="paidTo"]').fill('Corrected recipient');
      await correct.locator('button[type="submit"]').click();
      await expect(correct).toBeVisible();
      await expect(correct.locator('.ib-overlay__error')).toHaveText(expectedError);
      await correct.locator('.ib-modal__header button').click();
    }
  });

  test('validates correction overlay invalid submission and handles POST errors', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      let postCallCount = 0;
      await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });

      await page.route('**/api/expenses**', async (route) => {
        const request = route.request();
        const url = new URL(request.url());
        const expenseId = url.pathname.split('/')[3];

        if (request.method() === 'GET' && url.pathname.endsWith('/categories')) {
          await route.fulfill({
            status: 200,
            contentType: 'application/json',
            body: JSON.stringify([
              { id: 'category-rent', name: 'Office Rent' },
              { id: 'category-travel', name: 'Travel' },
            ]),
          });
          return;
        }

        if (request.method() === 'GET' && expenseId) {
          await route.fulfill({
            status: 200,
            contentType: 'application/json',
            body: JSON.stringify({
              ...DETAIL,
              id: 'expense-rent',
              categoryName: 'Office Rent',
              paidTo: 'Original Recipient',
            }),
          });
          return;
        }

        if (request.method() === 'POST') {
          postCallCount++;
          await route.fulfill({
            status: 500,
            contentType: 'application/json',
            body: JSON.stringify({ detail: 'Unable to save expense. Please try again.' }),
          });
          return;
        }

        await route.fulfill({
          status: 200,
          contentType: 'application/json',
          body: JSON.stringify({
            items: [EXPENSES[0]],
            totalCount: 1,
            pageNumber: 1,
            pageSize: 20,
          }),
        });
      });

      await page.goto('/expenses');
      await page.waitForLoadState('networkidle');
      await page.setViewportSize({ width: 1440, height: 900 });

      // Open correction overlay
      await page
        .locator('.desktop-table tbody tr')
        .filter({ hasText: 'Office Rent' })
        .getByRole('button')
        .first()
        .click();
      const correct = page.locator('.cdk-overlay-pane.correct-expense-dialog [role="dialog"]');
      await expect(correct).toBeVisible();

      // Test 1: Invalid correction (clear required field and submit)
      await correct.locator('input[formcontrolname="paidTo"]').fill('');
      await correct.locator('input[formcontrolname="paidTo"]').blur();
      await expect(correct.locator('.field-error')).toHaveCount(1);
      await expect(correct.locator('input[formcontrolname="paidTo"]')).toHaveAttribute(
        'aria-invalid',
        'true',
      );
      await correct.getByRole('button', { name: 'Correct Expense' }).click();
      // Overlay should remain visible, not submit
      await expect(correct).toBeVisible();

      // Test 2: Valid correction with POST error (server failure)
      await correct.locator('input[formcontrolname="paidTo"]').fill('New Recipient');
      await correct.getByRole('button', { name: 'Correct Expense' }).click();
      await page.waitForLoadState('networkidle');
      await expect(correct).toBeVisible();
      await expect(correct.locator('.ib-overlay__error')).toHaveText(
        'Unable to save expense. Please try again.',
      );
      expect(postCallCount).toBe(1);
      await correct.locator('.ib-modal__header button').click();

      await page.getByRole('button', { name: 'Record Expense' }).click();
      const record = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
      await fillExpenseForm(page, record, 'Travel');
      await record.getByRole('button', { name: 'Record Expense' }).click();
      await expect(record).toBeVisible();
      await expect(record.locator('.error-message')).toHaveText(
        'Unable to save expense. Please try again.',
      );
      expect(postCallCount).toBe(2);

      assertNoUnexpectedBrowserFailures(
        collector.failures.filter((failure) => !isExpectedExpensePostFailure(failure)),
      );
    } finally {
      collector.dispose();
    }
  });

  test('keeps long labels and overlays inside supported locale viewports', async ({
    page,
  }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'locale and viewport matrix');
    test.setTimeout(240_000);
    const collector = collectBrowserFailures(page);
    try {
      await openExpenses(page, { locale: 'hi-IN' });
      for (const viewport of [
        { width: 375, height: 667 },
        { width: 768, height: 1024 },
        { width: 1440, height: 900 },
      ]) {
        await page.setViewportSize(viewport);
        await expect(page.locator('.expenses-page')).toBeVisible();
        await assertNoHorizontalOverflow(page);
        await page.locator('.expenses-page ib-page-header button.ib-btn--primary').click();
        const overlay = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
        await expect(overlay).toBeVisible();
        await assertOverlayFits(page, overlay);
        await overlay.locator('.ib-modal__header button').click();
      }
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });
});

async function openExpenses(
  page: Page,
  options: {
    readonly state?: 'ready' | 'loading' | 'error' | 'empty';
    readonly locale?: string;
    readonly items?: readonly MockExpense[];
    readonly onListRequest?: (url: URL) => void;
    readonly postError?: string;
  } = {},
): Promise<void> {
  await mockExternalRequests(page, { authenticated: true, locale: options.locale ?? 'en-IN' });
  const state = options.state ?? 'ready';
  let items = [...(options.items ?? EXPENSES)];
  await page.route('**/api/expenses**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const expenseId = url.pathname.split('/')[3];

    if (state === 'loading' && request.method() === 'GET' && !expenseId) {
      await new Promise((resolve) => setTimeout(resolve, 1_000));
    }
    if (state === 'error') {
      await route.fulfill({
        status: 503,
        contentType: 'application/json',
        body: JSON.stringify({ detail: 'Unable to load expenses right now.' }),
      });
      return;
    }
    if (request.method() === 'GET' && url.pathname.endsWith('/categories')) {
      await fulfillJson(route, [
        { id: 'category-rent', name: 'Office Rent' },
        { id: 'category-travel', name: 'Travel' },
        { id: 'category-supplier', name: 'Supplier Payments' },
      ]);
      return;
    }
    if (request.method() === 'GET' && expenseId) {
      await fulfillJson(route, { ...DETAIL, ...items.find((item) => item.id === expenseId) });
      return;
    }
    if (request.method() === 'POST') {
      if (options.postError) {
        await route.fulfill({
          status: 500,
          contentType: 'application/json',
          body: JSON.stringify({ detail: options.postError }),
        });
        return;
      }
      const body = request.postDataJSON() as Record<string, unknown>;
      const updated = {
        ...DETAIL,
        id: `expense-new-${items.length}`,
        categoryName: body.categoryName as string,
        amount: body.amount as number,
        paidTo: body.paidTo as string,
        description: body.description as string | null,
        expenseDate: body.expenseDate as string,
      };
      if (expenseId) {
        items = items.map((item) => (item.id === expenseId ? { ...item, isVoided: true } : item));
      }
      items = [updated, ...items];
      await fulfillJson(route, updated);
      return;
    }
    options.onListRequest?.(url);
    const pageSize = Number(url.searchParams.get('pageSize') ?? 20);
    const pageNumber = Number(url.searchParams.get('page') ?? 1);
    const search = url.searchParams.get('search')?.toLowerCase();
    const status = url.searchParams.get('status') ?? 'all';
    const visibleItems = items
      .filter(
        (item) =>
          (!search ||
            (item.categoryName + ' ' + item.paidTo + ' ' + (item.description ?? ''))
              .toLowerCase()
              .includes(search)) &&
          (status === 'all' || item.isVoided === (status === 'voided')),
      )
      .sort(
        (left, right) =>
          right.expenseDate.localeCompare(left.expenseDate) ||
          (right.createdAt ?? '').localeCompare(left.createdAt ?? '') ||
          right.id.localeCompare(left.id),
      );
    await fulfillJson(route, {
      items:
        state === 'empty'
          ? []
          : visibleItems.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
      totalCount: state === 'empty' ? 0 : visibleItems.length,
      pageNumber,
      pageSize,
    });
  });
  await page.goto('/expenses');
  await waitForStablePage(page);
  await expect(page.locator('.expenses-page')).toBeVisible();
}

async function fulfillJson(route: import('@playwright/test').Route, body: unknown): Promise<void> {
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
}

async function fillExpenseForm(
  page: Page,
  overlay: import('@playwright/test').Locator,
  category: string,
): Promise<void> {
  await overlay.locator('input[formcontrolname="categoryName"]').fill(category);
  await overlay.locator('input[formcontrolname="amount"]').fill('1250');
  await overlay.locator('input[formcontrolname="paidTo"]').fill('Travel Partner');
  await overlay.locator('textarea[formcontrolname="description"]').fill('Client visit');
}

async function assertOverlayFits(
  page: Page,
  overlay: import('@playwright/test').Locator,
): Promise<void> {
  const bounds = await overlay.locator('.ib-modal').evaluate((element) => {
    const box = element.getBoundingClientRect();
    return { left: box.left, right: box.right, top: box.top, bottom: box.bottom };
  });
  const viewport = await page.evaluate(() => ({ width: innerWidth, height: innerHeight }));
  expect(bounds.left).toBeGreaterThanOrEqual(0);
  expect(bounds.right).toBeLessThanOrEqual(viewport.width);
  expect(bounds.top).toBeGreaterThanOrEqual(0);
  expect(bounds.bottom).toBeLessThanOrEqual(viewport.height);
}

async function assertNoHorizontalOverflow(page: Page): Promise<void> {
  const dimensions = await page.evaluate(() => ({
    body: document.body.scrollWidth,
    document: document.documentElement.scrollWidth,
    viewport: innerWidth,
  }));
  expect(dimensions.body).toBeLessThanOrEqual(dimensions.viewport + 5);
  expect(dimensions.document).toBeLessThanOrEqual(dimensions.viewport + 5);
}

function isExpectedExpensePostFailure(failure: {
  readonly kind: string;
  readonly message: string;
  readonly url?: string;
}): boolean {
  if (failure.kind === 'console') {
    return failure.message.includes('status of 500');
  }

  return (
    failure.kind === 'response' &&
    failure.message === 'HTTP 500' &&
    failure.url?.includes('/api/expenses') === true
  );
}
