import { expect, test } from '@playwright/test';
import { resolve } from 'node:path';
import { expectContrastAtLeast, hexToCssRgb } from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';
import { seedPalette } from './palette-matrix.fixture';
import { startStaticServer } from './static-server';

const account = '11111111-1111-4111-8111-111111111111';
const request = '22222222-2222-4222-8222-222222222222';
const protectedRoutes = [
  '/', '/registered-shops', '/security/sessions', '/security/recovery', '/audit',
  '/payments', '/payments/review', '/payments/refunds', `/payments/refunds/${account}/${request}/approve`,
  '/payments/documents', '/reports/money', '/attention/finance', '/attention/access',
  '/restrictions', '/restrictions/reopening', '/coverage-exceptions',
  `/accounts/${account}/coverage-transfers`, `/accounts/${account}/timeline`,
  `/accounts/${account}/coverage-exceptions`, '/accounts', '/catalogue', '/admin-users', '/admin-users/invite',
];
const publicRoutes = [
  '/auth/sign-in', '/auth/recovery', '/auth/bootstrap', '/auth/bootstrap/enrollment',
  '/auth/invitation', '/auth/mfa-enrollment',
];
const capabilities = [
  'billing', 'support', 'licensing-manager', 'security-administrator', 'shop-registrations.read',
  'admin.access.manage', 'admin.invitations.manage', 'admin.recovery.review', 'admin.audit.identity.read',
];

for (const width of [1440, 390]) {
  test(`capability-scoped route palette audit at ${width}px`, async ({ page }) => {
    test.setTimeout(120_000);
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    try {
      await page.setViewportSize({ width, height: 900 });
      await seedPalette(page, 'lagoon', 'dark');
      await page.route('**/api/admin/**', route => {
        if (new URL(route.request().url()).pathname === '/api/admin/auth/session') {
          return route.fulfill({ json: {
            adminId: account, sessionId: request, capabilities,
            accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
          } });
        }
        return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
      });
      for (const path of protectedRoutes) {
        await page.goto(server.origin + path);
        await expect(page).toHaveURL(server.origin + path);
        const heading = page.locator('main h1');
        await expect(heading, path).toBeVisible();
        const shell = path === '/admin-users/invite' ? '.adm-auth-shell' : '.adm-shell';
        await expect(page.locator(shell), path).toHaveCSS('background-color', hexToCssRgb('#0c2024'));
        await expectContrastAtLeast(heading, 4.5, `${path} heading`);
        expect(await page.evaluate(() => document.documentElement.scrollWidth), path).toBeLessThanOrEqual(width);
      }
    } finally {
      await server.close();
    }
  });

  test(`public authentication route palette audit at ${width}px`, async ({ page }) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    try {
      await page.setViewportSize({ width, height: 900 });
      await seedPalette(page, 'graphite', 'light');
      await page.route('**/api/admin/**', route => route.fulfill({ status: 401, json: { code: 'Fixture.Unauthenticated' } }));
      for (const path of publicRoutes) {
        await page.goto(server.origin + path);
        await expect(page).toHaveURL(server.origin + path);
        const heading = page.locator('main h1');
        await expect(heading, path).toBeVisible();
        await expect(page.locator('.adm-auth-shell'), path).toHaveCSS('background-color', hexToCssRgb('#eaecef'));
        await expectContrastAtLeast(heading, 4.5, `${path} heading`);
        expect(await page.evaluate(() => document.documentElement.scrollWidth), path).toBeLessThanOrEqual(width);
      }
    } finally {
      await server.close();
    }
  });
}

test('support-only session hides governance and reaches explicit denial pages', async ({ page }) => {
  const server = await startStaticServer(resolve('dist/ADMIN/browser'));
  try {
    await seedPalette(page, 'cobalt', 'dark');
    await page.route('**/api/admin/auth/session', route => route.fulfill({ json: {
      adminId: account, sessionId: request, capabilities: ['support'],
      accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
    } }));
    await page.goto(server.origin + '/');
    const nav = page.getByRole('navigation', { name: 'Console sections' });
    await expect(nav.getByRole('link', { name: 'Overview' })).toBeVisible();
    await expect(nav.locator('a[href="/admin-users"]')).toHaveCount(0);
    await expect(nav.locator('a[href="/catalogue"]')).toHaveCount(0);
    await page.goto(server.origin + '/not-a-console-route');
    await expect(page).toHaveURL(server.origin + '/');
    await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
    for (const [path, message] of [
      ['/admin-users', 'You cannot manage administrator access.'],
      ['/catalogue', 'Only a Licensing Manager can draft plans and the trial policy.'],
    ]) {
      await page.goto(server.origin + path);
      const alert = page.getByRole('alert');
      await expect(alert).toHaveText(message);
      await expectContrastAtLeast(alert, 4.5, `${path} denial`);
      await expect(page.locator('html')).toHaveAttribute('data-palette', 'cobalt');
    }
  } finally {
    await server.close();
  }
});
