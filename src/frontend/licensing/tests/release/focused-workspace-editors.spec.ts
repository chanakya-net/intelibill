import { expect, test, type Page } from '@playwright/test';
import { resolve } from 'node:path';
import { startStaticServer } from './static-server';

const administrator = {
  id: '11111111-1111-4111-8111-111111111111',
  email: 'operator@example.test',
  capabilities: ['support'],
  disabled: false,
  isCurrent: false,
  mfaEnrolled: true,
  version: 1,
};

async function stubEditorReads(page: Page): Promise<void> {
  const emptyPage = { items: [], nextCursor: null };
  const responses = new Map<string, unknown>([
    ['/api/admin/auth/session', {
      adminId: '22222222-2222-4222-8222-222222222222',
      sessionId: '33333333-3333-4333-8333-333333333333',
      capabilities: ['licensing-manager', 'admin.access.manage'],
      accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
    }],
    ['/api/admin/plans', emptyPage],
    ['/api/admin/trial-policy/draft', { draft: null }],
    ['/api/admin/catalogue/history', { ...emptyPage, currentTrialVersionId: null }],
    ['/api/admin/users', { items: [administrator], nextCursor: null }],
  ]);
  await page.route('**/api/admin/**', (route) => {
    const payload = responses.get(new URL(route.request().url()).pathname);
    return payload
      ? route.fulfill({ json: payload })
      : route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });
}

for (const { width, focused } of [{ width: 390, focused: true }, { width: 1440, focused: false }]) {
  test(`plan and administrator editors return keyboard focus at ${width}px`, async ({ page }) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    try {
      await page.setViewportSize({ width, height: 900 });
      await stubEditorReads(page);

      await page.goto(server.origin + '/catalogue');
      const plans = page.getByRole('heading', { name: 'Plans', exact: true });
      const newDraft = page.locator('adm-workspace-header').getByRole('button', { name: 'New plan draft' });
      await newDraft.press('Enter');
      const planBack = page.locator('.adm-focused-split__back');
      const planEditor = page.getByRole('region', { name: 'New plan draft' });
      await expect(planEditor).toBeVisible();
      if (focused) {
        await expect(planBack).toBeFocused();
        await expect(plans).toBeHidden();
        await expect(planEditor).toHaveCSS('border-top-width', '0px');
        await page.keyboard.press('Enter');
        await expect(plans).toBeFocused();
        await expect(planEditor).toBeHidden();
      } else {
        await expect(planBack).toBeHidden();
        await expect(plans).toBeVisible();
        await expect(newDraft).toBeFocused();
      }

      await page.goto(server.origin + '/admin-users');
      const administratorRow = page.getByTestId(`admin-row-${administrator.id}`);
      const filter = page.getByRole('searchbox');
      await filter.fill('operator');
      await administratorRow.press('Enter');
      const adminBack = page.locator('.adm-focused-split__back');
      const editor = page.locator('.cap-form');
      await expect(editor).toBeVisible();
      if (focused) {
        await expect(adminBack).toBeFocused();
        await expect(administratorRow).toBeHidden();
        await page.keyboard.press('Enter');
        await expect(filter).toBeFocused();
        await expect(filter).toHaveValue('operator');
        await expect(administratorRow).toBeVisible();
        await expect(editor).toBeHidden();
      } else {
        await expect(adminBack).toBeHidden();
        await expect(administratorRow).toBeFocused();
        await expect(filter).toHaveValue('operator');
      }
    } finally {
      await server.close();
    }
  });
}
