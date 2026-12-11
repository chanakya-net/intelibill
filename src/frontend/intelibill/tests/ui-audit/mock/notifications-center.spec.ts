import { requiredValue } from '../../helpers/required-value';
import type { Page } from '@playwright/test';
import { mkdir } from 'node:fs/promises';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';

import type { ExportJobDto } from '../../../../shared/api/src/export-job';
import { expectAxeColorContrastClean } from '../fixtures/palette-audit.helper';
import {
  createShellScenario,
  filterDeclaredShellFailures,
  installShellFixture,
} from '../fixtures/shell.fixture';
import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  waitForStablePage,
} from '../support/audit-page';

const SAMPLE_JOBS: readonly ExportJobDto[] = [
  {
    id: 'job-ready-1',
    shopId: 'shop-primary',
    kind: 'Sales',
    state: 'Completed',
    operationKey: 'op-ready-1',
    parameters: { format: 'xlsx', level: 'summary', startDate: '2026-07-01', endDate: '2026-07-29' },
    requestedBy: 'user-owner',
    createdAt: '2026-07-29T09:15:00.000Z',
    startedAt: '2026-07-29T09:15:02.000Z',
    completedAt: '2026-07-29T09:15:10.000Z',
    expiresAt: '2026-07-30T09:15:10.000Z',
    fileName: 'sales-summary-2026-07.xlsx',
    contentType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    sizeBytes: 48200,
    contentSha256: 'a'.repeat(64),
    resultMetadata: null,
    errorCode: null,
    errorMessage: null,
    canDownload: true,
  },
  {
    id: 'job-running-1',
    shopId: 'shop-primary',
    kind: 'Gstr1',
    state: 'Running',
    operationKey: 'op-running-1',
    parameters: { returnType: 'gstr1', period: '2026-07', format: 'json' },
    requestedBy: 'user-owner',
    createdAt: '2026-07-29T09:20:00.000Z',
    startedAt: '2026-07-29T09:20:01.000Z',
    completedAt: null,
    expiresAt: null,
    fileName: null,
    contentType: null,
    sizeBytes: null,
    contentSha256: null,
    resultMetadata: null,
    errorCode: null,
    errorMessage: null,
    canDownload: false,
  },
  {
    id: 'job-failed-1',
    shopId: 'shop-primary',
    kind: 'TallyBatch',
    state: 'Failed',
    operationKey: 'op-failed-1',
    parameters: { from: '2026-07-01', to: '2026-07-29', scope: 'All', mode: 'OnlyNew' },
    requestedBy: 'user-owner',
    createdAt: '2026-07-29T09:10:00.000Z',
    startedAt: '2026-07-29T09:10:02.000Z',
    completedAt: '2026-07-29T09:10:09.000Z',
    expiresAt: null,
    fileName: null,
    contentType: null,
    sizeBytes: null,
    contentSha256: null,
    resultMetadata: null,
    errorCode: 'ExportJob.ExecutionFailed',
    errorMessage: null,
    canDownload: false,
  },
];

async function maybeCapture(
  page: Page,
  filename: string,
): Promise<void> {
  const dir = process.env['SWARM_CAPTURE_DIR'];
  if (!dir) {
    return;
  }
  await mkdir(dir, { recursive: true });
  await page.screenshot({ path: join(dir, filename), fullPage: false, animations: 'disabled' });
}

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('notifications center', () => {
  for (const theme of ['light', 'dark'] as const) {
    test(`renders queued, ready, and failed exports with accessible contrast (${theme})`, async ({
      page,
    }, testInfo) => {
      const scenario = createShellScenario({
        role: 'Owner',
        theme,
        exportJobs: SAMPLE_JOBS,
      });
      const collector = collectBrowserFailures(page);
      const isDesktop = testInfo.project.name === 'chromium-desktop';

      try {
        await installShellFixture(page, scenario);
        await page.goto('/sales');
        await waitForStablePage(page);

        const bell = page.getByTestId('notifications-bell');
        await expect(bell).toBeVisible();
        await expect(page.getByTestId('notifications-badge')).toHaveText('3');

        await bell.focus();
        await page.keyboard.press('Enter');

        const panel = page.getByTestId('notifications-panel');
        await expect(panel).toBeVisible();
        await expect(panel.getByTestId('notification-item')).toHaveCount(3);
        await expect(panel.getByTestId('notification-action-download')).toBeVisible();
        await expect(panel.getByTestId('notification-action-retry')).toBeVisible();
        await expect(panel).toContainText('sales-summary-2026-07.xlsx');

        const box = await panel.boundingBox();
        const viewport = requiredValue(page.viewportSize());
        expect(box).not.toBeNull();
        expect(requiredValue(box).x).toBeGreaterThanOrEqual(0);
        expect(requiredValue(box).x + requiredValue(box).width).toBeLessThanOrEqual(viewport.width + 1);

        await expectAxeColorContrastClean(page, '[data-testid="notifications-panel"]');

        if (isDesktop) {
          await maybeCapture(page, `notifications-center-desktop-${theme}.png`);
        } else if (theme === 'light') {
          await maybeCapture(page, 'notifications-center-mobile-light.png');
        }

        await panel.getByTestId('notifications-mark-all-read').click();
        await expect(page.getByTestId('notifications-badge')).toHaveCount(0);

        await page.keyboard.press('Escape');
        await expect(panel).toHaveCount(0);
        await expect(bell).toBeFocused();

        assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
      } finally {
        collector.dispose();
      }
    });
  }

  test('renders empty state cleanly for Staff without requesting export jobs', async ({ page }) => {
    const scenario = createShellScenario({ role: 'Staff', exportJobs: SAMPLE_JOBS });
    const collector = collectBrowserFailures(page);
    let exportJobRequests = 0;

    try {
      await installShellFixture(page, scenario);
      page.on('request', (req) => {
        if (new URL(req.url()).pathname.startsWith('/api/exports/jobs')) {
          exportJobRequests += 1;
        }
      });

      await page.goto('/sales');
      await waitForStablePage(page);

      const bell = page.getByTestId('notifications-bell');
      await expect(bell).toBeVisible();
      await expect(page.getByTestId('notifications-badge')).toHaveCount(0);

      await bell.click();
      const panel = page.getByTestId('notifications-panel');
      await expect(panel).toBeVisible();
      await expect(panel.getByTestId('notifications-empty')).toBeVisible();
      expect(exportJobRequests).toBe(0);

      await page.keyboard.press('Escape');
      await expect(panel).toHaveCount(0);
      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
    }
  });

  test('keeps topbar bell and navigation controls inside viewport with long labels', async ({
    page,
  }) => {
    const scenario = createShellScenario({
      role: 'Owner',
      longLabels: true,
      exportJobs: SAMPLE_JOBS,
    });
    const collector = collectBrowserFailures(page);

    try {
      await installShellFixture(page, scenario);
      await page.goto('/sales');
      await waitForStablePage(page);

      const viewport = requiredValue(page.viewportSize());
      const bell = page.getByTestId('notifications-bell');
      await expect(bell).toBeVisible();
      const bellBox = await bell.boundingBox();
      expect(bellBox).not.toBeNull();
      expect(requiredValue(bellBox).x).toBeGreaterThanOrEqual(0);
      expect(requiredValue(bellBox).x + requiredValue(bellBox).width).toBeLessThanOrEqual(viewport.width);

      const docWidth = await page.evaluate(() => document.documentElement.scrollWidth);
      expect(docWidth).toBeLessThanOrEqual(viewport.width);

      assertNoUnexpectedBrowserFailures(filterDeclaredShellFailures(collector.failures, scenario));
    } finally {
      collector.dispose();
    }
  });
});
