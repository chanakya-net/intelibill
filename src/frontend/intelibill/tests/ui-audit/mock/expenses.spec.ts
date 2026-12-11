import { expect, test } from '@playwright/test';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures } from '../support/audit-page';
import { chooseStatusFilter } from './filter.helpers';
import {
  openExpenses,
  EXPENSES,
  assertNoHorizontalOverflow,
  fillExpenseForm,
  assertOverlayFits,
  LOCALE_EXPECTATIONS,
  correctionPageItems,
  mockExpensePostFailure,
  isExpectedExpensePostFailure,
} from './expenses.fixture';

// eslint-disable-next-line max-lines-per-function -- Preserve Playwright's suite scope and registration order.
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
    const items = correctionPageItems();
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
        await expect(headerLocator).toContainText(expected['categoryLabel']);
        const statusCells = page.locator('.desktop-table tbody').getByText(expected['statusActive']);
        await expect(statusCells.first()).toBeVisible();
        const voidedCells = page.locator('.desktop-table tbody').getByText(expected['statusVoided']);
        await expect(voidedCells.first()).toBeVisible();
      } else {
        const activeCard = page.locator('.expense-card').filter({ hasText: expected['statusActive'] });
        await expect(activeCard.first().locator('.status-badge')).toHaveText(expected['statusActive']);
        await expect(activeCard.first().locator('.expense-card__actions')).toContainText('सुधारें');
      }

      // Open record overlay and assert translated button label and validation text
      await page.getByRole('button', { name: expected['recordButton'] }).click();
      const record = page.locator('.cdk-overlay-pane.record-expense-dialog [role="dialog"]');
      await expect(record).toBeVisible();
      await record.getByRole('button', { name: expected['recordButton'] }).click();
      await expect(record.locator('.field-error').first()).toContainText(
        expected['validationRequired'],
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
      await mockExpensePostFailure(page, () => {
        postCallCount++;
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
