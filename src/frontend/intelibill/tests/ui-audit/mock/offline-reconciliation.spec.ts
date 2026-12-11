import { readFile } from 'node:fs/promises';
import { expect, test, type Page } from '@playwright/test';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import { assertNoUnexpectedBrowserFailures, collectBrowserFailures, mockExternalRequests } from '../support/audit-page';
import { assertNoClippedControls } from './layout-clipping.helpers';
import {
  OPEN_CASES,
  LOCAL_RECORDS,
  OTHER_CASHIER_ID,
  SHOP_ID,
  DEVICE_ID,
  summary,
  licenceHistoryReviewCaseDetail,
  licenceHistoryReviewHistoryEvidence,
  caseDetail,
} from './reconciliation-data.fixture';
import {
  installConsoleScenario,
  fulfillJson,
  visitConsole,
  waitForList,
  closeMobileDetailIfOpen,
  assertNoPageOverflow,
} from './reconciliation.helpers';
import AxeBuilder from '@axe-core/playwright';
import {
  resolveHeldInvoice,
  installHistoryRoutes,
  checkHeldHistory,
  retryLicenceHistory,
  linkAndCheckLegacyCase,
  checkStaffHistory,
} from './reconciliation-history.helpers';

// eslint-disable-next-line max-lines-per-function -- Preserve Playwright's suite scope and registration order.
test.describe('offline-reconciliation', () => {
  test('scrolls case rows and keeps the filter and pager visible', async ({ page }, testInfo) => {
    await installConsoleScenario(page, {});
    const items = Array.from({ length: 20 }, (_, index) => ({
      ...OPEN_CASES[0],
      caseId: `scroll-case-${index}`,
      invoiceNumber: `OFF-2026-SCROLL-${index}`,
    }));
    await page.route(/\/api\/offline-reconciliation\?/, (route) => fulfillJson(route, {
      items,
      page: 1,
      pageSize: 20,
      totalCount: 26,
      unresolvedCount: 26,
    }));
    await visitConsole(page);
    await page.locator('[data-testid="rec-tab-cases"]').click();
    const rows = page.locator('.case-row');
    await expect(rows).toHaveCount(20);
    const viewport = page.locator('.cases-table-wrap');
    const controls = page.locator('.cases-controls');
    const header = viewport.locator('thead th').first();
    const footer = page.locator('.cases-footer');
    await expect(footer).toBeInViewport();
    const top = (locator: ReturnType<Page['locator']>) =>
      locator.evaluate((element) => Math.round(element.getBoundingClientRect().top));
    const before = await Promise.all([top(controls), top(header), top(footer)]);
    await rows.first().locator('td').first().hover();
    await page.mouse.wheel(0, 320);
    await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
    expect(await Promise.all([top(controls), top(header), top(footer)])).toEqual(before);

    const openCase = rows.nth(4).getByRole('button');
    await openCase.click();
    await expect(page.locator('.case-detail')).toBeVisible();
    if (testInfo.project.name === 'chromium-mobile') {
      const dialog = page.getByRole('dialog');
      await expect(dialog.locator('.case-detail')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(dialog).toBeHidden();
      await expect(openCase).toBeFocused();
    } else {
      await expect(viewport).toBeInViewport();
      await expect(page.getByRole('dialog')).toHaveCount(0);
    }
  });

  test('lists local and server work, filters, pages, and resolves a case through a version conflict', async ({ page }) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('409') && message.includes('Failed to load resource'),
      ignoreResponse: (response) => response.url().includes('/resolve') && response.status() === 409,
    });
    const resolveBodies: Record<string, unknown>[] = [];
    try {
      await installConsoleScenario(page, { resolveBodies, seed: true });
      await visitConsole(page);

      await page.locator('[data-testid="rec-tab-browser"]').click();
      const unsent = page.locator('.queue-group.unsent .queue-row');
      await expect(unsent).toHaveCount(1);
      await expect(unsent).toContainText(LOCAL_RECORDS[0].invoiceNumber);
      await expect(unsent.locator('a.print-link')).toHaveAttribute('href', '/sales/own-failed/print?offline=1');

      const awaiting = page.locator('.queue-group.awaiting .queue-row');
      await expect(awaiting).toHaveCount(2);
      await expect(awaiting.first()).toContainText(OTHER_CASHIER_ID);
      await expect(page.locator('.queue-group.awaiting button')).toHaveCount(0);

      await page.locator('[data-testid="rec-tab-recovery"]').click();
      await expect(page.locator('.handoff-notice.unsafe')).toContainText(
        '4 invoices for this shop on this browser have not reached the server.'
      );

      await page.locator('[data-testid="rec-tab-cases"]').click();
      await expect(page.locator('.case-row')).toHaveCount(3);
      await expect(page.locator('.cases-table')).toContainText('Reached the server after its invoice range expired');
      await expect(page.locator('.unresolved-count')).toContainText('3 unresolved');

      const resolvedResponse = waitForList(page, 'resolved', '1');
      await page.locator('.case-status-filter').getByRole('button', { name: 'Resolved', exact: true }).click();
      await resolvedResponse;
      await expect(page.locator('.case-row')).toHaveCount(1);
      await expect(page.locator('.cases-table')).toContainText('OFF-RESOLVED-ONLY');

      const openResponse = waitForList(page, 'open', '1');
      await page.locator('.case-status-filter').getByRole('button', { name: 'Open', exact: true }).click();
      await openResponse;
      const pageTwo = waitForList(page, 'open', '2');
      await page.locator('.cases-paginator .ib-pagination__controls button').last().click();
      await pageTwo;
      await expect(page.locator('.cases-table')).toContainText('OFF-PAGE-TWO-ONLY');
      await page.locator('.cases-paginator .ib-pagination__controls button').first().click();
      await expect(page.locator('.case-row')).toHaveCount(3);

      await resolveHeldInvoice(page, resolveBodies);

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps the console usable in every locale and audit viewport', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-mobile', 'manual locale and viewport matrix');
    test.setTimeout(180_000);
    const collector = collectBrowserFailures(page);
    try {
      for (const locale of SUPPORTED_LANGUAGES) {
        for (const viewport of [
          { width: 1440, height: 900 },
          { width: 360, height: 800 },
        ]) {
          await page.unrouteAll({ behavior: 'ignoreErrors' });
          await installConsoleScenario(page, { locale, seed: true });
          await page.setViewportSize(viewport);
          await visitConsole(page);
          await expect(page.locator('.case-row')).toHaveCount(3);
          await page.locator('.case-row').first().locator('.case-open-btn').click();
          await page.locator('[data-testid="detail-tab-invoice"]').click();
          await expect(page.locator('.case-detail .snapshot-lines')).toBeVisible();
          await expect(page.locator('.reconciliation-page')).not.toContainText('sales.offlineReconciliation.');
          await expect(page.locator('.reconciliation-page')).not.toContainText('sales.history.');
          await expect(page.locator('.cases-table-wrap')).toHaveCSS('overflow-x', 'auto');
          await assertNoPageOverflow(page);
        }
      }
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('presents loading, empty, and error feedback', async ({ page }) => {
    const loadingCollector = collectBrowserFailures(page);
    try {
      await installConsoleScenario(page, { listState: 'loading' });
      await page.goto('/sales/offline-reconciliation');
      await expect(page.locator('.cases-table .ib-skeleton').first()).toBeVisible();
      await expect(page.locator('button.refresh-cases-btn')).toBeDisabled();
      await expect(page.locator('.case-row')).toHaveCount(3);

      await page.locator('.case-row').first().locator('.case-open-btn').click();
      await expect(page.locator('.detail-loading')).toBeVisible();
      await expect(page.locator('.case-detail .detail-grid')).toBeVisible();
      assertNoUnexpectedBrowserFailures(loadingCollector.failures);
    } finally {
      loadingCollector.dispose();
    }

    const emptyCollector = collectBrowserFailures(page);
    try {
      await page.unrouteAll({ behavior: 'ignoreErrors' });
      await installConsoleScenario(page, { listState: 'empty' });
      await visitConsole(page);
      await expect(page.locator('.case-empty')).toContainText('No cases match this filter.');
      await page.locator('[data-testid="rec-tab-browser"]').click();
      await expect(page.locator('.queue-empty')).toContainText('Every invoice billed on this browser has reached the server.');
      await page.locator('[data-testid="rec-tab-recovery"]').click();
      await expect(page.locator('.handoff-notice.safe')).toBeVisible();
      await expect(page.locator('button.export-bundle-btn')).toBeDisabled();
      assertNoUnexpectedBrowserFailures(emptyCollector.failures);
    } finally {
      emptyCollector.dispose();
    }

    const errorCollector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('503') && message.includes('Failed to load resource'),
      ignoreResponse: (response) => response.url().includes('/api/offline-reconciliation') && response.status() === 503,
    });
    try {
      await page.unrouteAll({ behavior: 'ignoreErrors' });
      await installConsoleScenario(page, { listState: 'error' });
      await visitConsole(page);
      await expect(page.locator('.cases-error[role="alert"]')).toContainText('Review cases could not be loaded.');
      await expect(page.locator('.cases-panel')).toBeVisible();
      assertNoUnexpectedBrowserFailures(errorCollector.failures);
    } finally {
      errorCollector.dispose();
    }
  });

  test('exports a support bundle and imports one with per-invoice results', async ({ page }) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('400') && message.includes('Failed to load resource'),
      ignoreResponse: (response) => response.url().includes('/recovery-submissions') && response.status() === 400,
    });
    const recoveryBodies: string[] = [];
    try {
      await installConsoleScenario(page, { seed: true, recoveryBodies });
      await visitConsole(page);
      await page.locator('[data-testid="rec-tab-recovery"]').click();
      await expect(page.locator('.handoff-notice.unsafe')).toBeVisible();

      const downloadEvent = page.waitForEvent('download');
      await page.locator('button.export-bundle-btn').click();
      const download = await downloadEvent;
      expect(download.suggestedFilename()).toMatch(/^offline-recovery-ui-audit-console-device-\d{12}\.json$/);
      const bundleText = await readFile(await download.path(), 'utf8');
      const bundle = JSON.parse(bundleText) as { invoices: { clientSaleId: string }[]; checksum: string };
      expect(bundle.invoices.map((invoice) => invoice.clientSaleId).sort()).toEqual(
        ['held', 'other-failed', 'other-pending', 'own-failed'],
      );
      expect(bundleText).not.toMatch(/token|session|password/i);
      await expect(page.locator('.handoff-notice.safe')).toContainText('carries all 4 unsynced invoices');
      await expect(page.locator('.last-export')).toContainText(bundle.checksum.slice(0, 12));

      const fileInput = page.locator('.import-box input[type="file"]');
      await fileInput.setInputFiles({ name: 'tampered.json', mimeType: 'application/json', buffer: Buffer.from('{"format":"x"}') });
      await page.locator('button.submit-import-btn').click();
      await expect(page.locator('.import-error')).toContainText('This backup file failed its safety check.');

      await fileInput.setInputFiles({ name: download.suggestedFilename(), mimeType: 'application/json', buffer: Buffer.from(bundleText) });
      await page.locator('button.submit-import-btn').click();
      const results = page.locator('.import-result');
      await expect(results).toHaveCount(3);
      await expect(results.nth(1)).toContainText('The invoice number was not reserved for the bundle');
      await expect(results.nth(2).locator('a.print-link')).toHaveAttribute('href', '/sales/sale-recovered-001/print');
      expect(recoveryBodies).toHaveLength(2);
      expect(JSON.parse(recoveryBodies[1]).bundle.checksum).toBe(bundle.checksum);

      await results.first().getByRole('button', { name: 'Open case' }).click();
      await expect(page.locator('.case-detail')).toBeVisible();

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps import for owners and managers and shows stale server state while offline', async ({ page }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installConsoleScenario(page, { seed: true, role: 'Staff' });
      await visitConsole(page);
      await expect(page.locator('.case-row')).toHaveCount(3);
      await page.locator('[data-testid="rec-tab-recovery"]').click();
      await expect(page.locator('.import-box')).toHaveCount(0);
      await expect(page.locator('button.export-bundle-btn')).toBeEnabled();

      await page.locator('[data-testid="rec-tab-cases"]').click();
      await page.locator('.case-row').first().locator('.case-open-btn').click();
      await expect(page.locator('.case-detail .case-status')).toContainText('Open');
      await page.evaluate(() => window.dispatchEvent(new Event('offline')));

      await expect(page.locator('.stale-notice')).toContainText('The server cannot be reached.');
      await expect(page.locator('button.refresh-cases-btn')).toBeDisabled();
      await expect(page.locator('button.resolve-submit-btn')).toBeDisabled();
      await expect(page.locator('.case-detail .case-status')).toContainText('Open');

      await page.locator('[data-testid="rec-tab-browser"]').click();
      await expect(page.locator('.queue-group.unsent button')).toBeDisabled();
      await page.locator('[data-testid="rec-tab-recovery"]').click();
      await expect(page.locator('button.export-bundle-btn')).toBeEnabled();

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('LicenceHistoryReview holds uncertain licence history, reloads after authority change, and resolves safely', async ({
    page,
  }, testInfo) => {
    const collector = collectBrowserFailures(page, {
      ignoreConsole: (message) => message.includes('409') && message.includes('Failed to load resource'),
      ignoreResponse: (response) => response.url().includes('/resolve') && response.status() === 409,
    });
    const resolveBodies: Record<string, unknown>[] = [];
    const screenshotDir = process.env['LICENCE_HISTORY_REVIEW_SCREENSHOT_DIR'];
    const state = { keyRestored: false, retryResolveAttempts: 0 };
    try {
      await installHistoryRoutes(page, state, resolveBodies);
      const detail = await checkHeldHistory(page, testInfo, screenshotDir);
      state.keyRestored = true;
      await retryLicenceHistory(page, testInfo, screenshotDir, detail, resolveBodies);
      await linkAndCheckLegacyCase(page, detail, resolveBodies);
      await assertNoPageOverflow(page);
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('LicenceHistoryReview enforces staff visibility and renders licence history cleanly in all 9 locales', async ({
    page,
  }) => {
    test.setTimeout(180_000);
    const collector = collectBrowserFailures(page);
    try {
      await checkStaffHistory(page);
      // All 9 locales render translated licence history evidence without raw keys, raw codes, or overflow.
      for (const locale of SUPPORTED_LANGUAGES) {
        await page.unrouteAll({ behavior: 'ignoreErrors' });
        await mockExternalRequests(page, {
          authenticated: true,
          locale,
          localStorageEntries: { [`intelibill.offlineSales.deviceId.v1:${SHOP_ID}`]: DEVICE_ID },
        });
        await page.route('**/api/offline-reconciliation**', async (route) => {
          const url = new URL(route.request().url());
          if (url.pathname === '/api/offline-reconciliation') {
            await fulfillJson(route, {
              items: [
                summary(
                  'case-licence-history-review-loc',
                  'A/2627/000904',
                  'LicenseHistoryReview',
                  'OfflineLicenceHistory.EvidenceInvalid'
                ),
              ],
              page: 1,
              pageSize: 20,
              totalCount: 1,
              unresolvedCount: 1,
            });
            return;
          }
          await fulfillJson(
            route,
            licenceHistoryReviewCaseDetail('case-licence-history-review-loc', {
              availableActions: ['Escalate'],
              licenceHistory: licenceHistoryReviewHistoryEvidence(false, false, true),
            }),
          );
        });

        await visitConsole(page);
        await page.locator('.case-row').first().locator('.case-open-btn').click();
        await expect(page.locator('.case-detail .licence-history')).toBeVisible();
        await expect(page.locator('.case-detail .observation-item')).toHaveCount(1);
        await expect(page.locator('.reconciliation-page')).not.toContainText('sales.offlineReconciliation.');
        await expect(page.locator('.reconciliation-page')).not.toContainText('sales.history.');
        await expect(page.locator('.reconciliation-page')).not.toContainText('OfflineLicenceHistory.');
        await expect(page.locator('.reconciliation-page')).not.toContainText('VerificationKeyUnavailable');
        await assertNoPageOverflow(page);
      }

      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('renders case detail definition lists without invalid children including expiry review', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    const expirySummary = summary(
      'case-expiry',
      'OFF-2026-27-0009',
      'ExpiryReview',
      'OfflineReconciliation.ExpiryReviewRequired',
    );
    try {
      await mockExternalRequests(page, {
        authenticated: true,
        locale: 'en-IN',
        localStorageEntries: { [`intelibill.offlineSales.deviceId.v1:${SHOP_ID}`]: DEVICE_ID },
      });
      await page.route('**/api/offline-reconciliation**', async (route) => {
        const url = new URL(route.request().url());
        if (url.pathname === '/api/offline-reconciliation') {
          await fulfillJson(route, {
            items: [OPEN_CASES[0], expirySummary],
            page: 1,
            pageSize: 20,
            totalCount: 2,
            unresolvedCount: 2,
          });
          return;
        }
        const detailMatch = url.pathname.match(/^\/api\/offline-reconciliation\/([^/]+)$/);
        if (detailMatch?.[1] === 'case-expiry') {
          await fulfillJson(
            route,
            caseDetail('case-expiry', {
              invoiceNumber: 'OFF-2026-27-0009',
              issueType: 'ExpiryReview',
              reasonCodes: ['OfflineReconciliation.ExpiryReviewRequired'],
            }),
          );
          return;
        }
        await fulfillJson(route, caseDetail('case-held'));
      });

      await visitConsole(page);
      for (const invoiceNumber of ['OFF-2026-27-0002', 'OFF-2026-27-0009']) {
        await closeMobileDetailIfOpen(page);
        await page.locator('.case-row', { hasText: invoiceNumber }).locator('.case-open-btn').click();
        const detail = page.locator('.case-detail');
        await expect(detail.locator('dl.detail-grid')).toBeVisible();
        await expect(detail.locator('dl.detail-grid details')).toHaveCount(0);
        await expect(detail.locator('dl.detail-grid > div > p')).toHaveCount(0);
        const scan = await new AxeBuilder({ page })
          .include('.case-detail')
          .withRules(['definition-list', 'dlitem'])
          .analyze();
        expect(scan.violations).toEqual([]);
      }
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });

  test('keeps offline reconciliation tabs and filters unclipped across responsive widths', async ({
    page,
  }) => {
    const collector = collectBrowserFailures(page);
    try {
      await installConsoleScenario(page, {});
      for (const viewport of [
        { width: 320, height: 800 },
        { width: 640, height: 800 },
        { width: 1280, height: 900 },
      ]) {
        await page.setViewportSize(viewport);
        await visitConsole(page);
        await expect(page.locator('.cases-controls')).toBeVisible();
        await assertNoClippedControls(page.locator('.console-tabs'));
        await assertNoClippedControls(page.locator('.cases-controls'));
      }
      assertNoUnexpectedBrowserFailures(collector.failures);
    } finally {
      collector.dispose();
    }
  });
});
