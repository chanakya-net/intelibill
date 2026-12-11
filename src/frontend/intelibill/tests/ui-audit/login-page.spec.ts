import type { Page } from '@playwright/test';
import { mkdir, writeFile } from 'node:fs/promises';
import { join } from 'node:path';

import { expect, test } from '@playwright/test';

import {
  assertNoUnexpectedBrowserFailures,
  collectBrowserFailures,
  compareScreenshot,
  isBaselineRequired,
  isBaselineUpdateEnabled,
  mockExternalRequests,
  waitForStablePage,
} from './support/audit-page';
import { AUDIT_VIEWPORTS, assertLoginLayout } from './support/layout-assertions';
import { writeRedactedArtifacts } from './support/artifact-redaction';

test.describe('login page UI audit', () => {
  test('renders without layout or browser failures @ib-default-baseline light', async ({ page }, testInfo) => {
    await runLoginBaselineAudit(page, testInfo.project.name, 'light');
  });

  test('renders dark IB-Default baseline without layout or browser failures @ib-default-baseline dark', async ({
    page,
  }, testInfo) => {
    await runLoginBaselineAudit(page, testInfo.project.name, 'dark');
  });
});

async function runLoginBaselineAudit(
  page: Page,
  projectName: string,
  mode: 'light' | 'dark',
): Promise<void> {
  const viewport = getAuditViewport(projectName);
  const collector = collectBrowserFailures(page);
  const artifactName = mode === 'light' ? `login-${viewport.name}` : `login-${viewport.name}-dark`;
  const requireBaseline = isBaselineRequired(process.env);
  const result: Record<string, unknown> = {
    page: '/login',
    mode,
    viewport,
    baselineMode: isBaselineUpdateEnabled(process.env),
    requireBaseline,
    status: 'running',
    failures: collector.failures,
  };

  try {
    await loadAndAssertLoginSurface(page, viewport, mode);
    const screenshot = await compareScreenshot({
      page,
      baselinePath: join(process.cwd(), '.ui-audit', 'baselines', `${artifactName}.png`),
      updateBaseline: isBaselineUpdateEnabled(process.env),
      requireBaseline,
    });
    if (requireBaseline) {
      expect(screenshot.status).toBe('matched');
    }
    result['screenshot'] = { status: screenshot.status };
    await writeScreenshot(artifactName, screenshot.bytes);
    assertNoUnexpectedBrowserFailures(collector.failures);
    result['status'] = 'passed';
  } catch (error) {
    result['status'] = 'failed';
    result['error'] = error instanceof Error ? error.message : String(error);
    throw error;
  } finally {
    result['failures'] = collector.failures;
    await writeRedactedArtifacts({
      outputDir: join(process.cwd(), '.ui-audit', 'reports'),
      name: artifactName,
      html: await page.content().catch(() => ''),
      result,
    });
    collector.dispose();
  }
}

async function loadAndAssertLoginSurface(
  page: Page,
  viewport: (typeof AUDIT_VIEWPORTS)[number],
  mode: 'light' | 'dark',
): Promise<void> {
  await page.addInitScript((selectedMode) => {
    localStorage.setItem('intelibill.theme.v1', selectedMode);
    localStorage.removeItem('intelibill.merchant.palette.v1');
  }, mode);
  await mockExternalRequests(page);
  await page.goto('/login');
  await waitForStablePage(page);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'ib-default');
  await expect(page.locator('.ib-auth-card')).toBeVisible();
  await expect(page.locator('#identifier')).toBeVisible();
  await expect(page.locator('#password')).toBeVisible();
  await expect(page.locator('button[type="submit"]')).toBeVisible();
  await assertLoginLayout(page, viewport);
}

function getAuditViewport(projectName: string) {
  const viewport = projectName.includes('mobile') ? AUDIT_VIEWPORTS[0] : AUDIT_VIEWPORTS[1];
  return viewport;
}

async function writeScreenshot(name: string, bytes: Buffer): Promise<void> {
  const path = join(process.cwd(), '.ui-audit', 'screenshots', `${name}.png`);
  await mkdir(join(process.cwd(), '.ui-audit', 'screenshots'), { recursive: true });
  await writeFile(path, bytes);
}
