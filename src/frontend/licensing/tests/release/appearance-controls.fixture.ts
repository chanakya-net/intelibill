import type { Page } from '@playwright/test';

export const CANONICAL_PALETTES = ['IB-Default', 'Indigo Ink', 'Cobalt', 'Graphite', 'Lagoon'] as const;
const SESSION_PAYLOAD = {
  adminId: 'a3333333-3333-4333-8333-333333333333',
  sessionId: 'a4444444-4444-4444-8444-444444444444',
  capabilities: ['billing', 'support'],
};

export interface AuthFixtureController {
  setAuthenticated(value: boolean): void;
}

export async function installAdminAuthRoutes(page: Page, initialAuth: boolean): Promise<AuthFixtureController> {
  let authenticated = initialAuth;
  await page.route('**/api/admin/auth/session', (route) => {
    if (!authenticated) {
      return route.fulfill({ status: 401, json: { code: 'AdminAuth.Unauthenticated' } });
    }
    return route.fulfill({
      json: { ...SESSION_PAYLOAD, accessExpiresAt: new Date(Date.now() + 300_000).toISOString() },
    });
  });
  await page.route('**/api/admin/auth/sign-in/context', (route) =>
    route.fulfill({ json: { requestToken: 'release-csrf-token' } }),
  );
  await page.route('**/api/admin/auth/sign-out', (route) => {
    authenticated = false;
    return route.fulfill({ status: 204, body: '' });
  });
  return {
    setAuthenticated(value) {
      authenticated = value;
    },
  };
}

export async function readAppearanceStorage(page: Page) {
  return page.evaluate(() => ({
    mode: localStorage.getItem('intelibill.theme.v1'),
    licensing: localStorage.getItem('intelibill.licensing.palette.v1'),
    merchant: localStorage.getItem('intelibill.merchant.palette.v1'),
  }));
}
