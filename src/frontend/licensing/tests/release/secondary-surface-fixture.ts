import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import type { Page } from '@playwright/test';

const fixtures = ['finance', 'access'].map(name => JSON.parse(readFileSync(
  resolve(`../../../tests/contracts/licensing/${name}-attention-v1.json`), 'utf-8',
)).sample);
const account = '11111111-1111-4111-8111-111111111111';
const capabilities = ['billing', 'support', 'licensing-manager', 'security-administrator', 'admin.audit.identity.read'];

export async function installSecondaryFixtures(page: Page): Promise<void> {
  await page.route('**/api/admin/**', route => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/api/admin/auth/session') return route.fulfill({ json: {
      adminId: account, sessionId: account, capabilities, accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
    } });
    if (path === '/api/admin/attention/finance') return route.fulfill({ json: fixtures[0] });
    if (path === '/api/admin/attention/access') return route.fulfill({ json: fixtures[1] });
    if (path === '/api/admin/audit') return route.fulfill({ json: { items: [{
      id: account, scope: 'provider-identity', action: 'sign-in-succeeded', outcome: 'succeeded',
      occurredAt: '2028-01-31T04:33:00Z', actorKind: 'admin', actorId: account,
      reasonCode: null, correlationId: null, before: null, after: null,
    }], nextCursor: null } });
    if (path === '/api/admin/plans') return route.fulfill({ json: { items: [{
      planId: account, kind: 'single-shop', draft: {
        name: 'Fixture plan', monthlyPricePaise: 50000, annualPricePaise: 500000, includedShops: 1,
        membersPerShop: 5, extraShopsOffered: false, extraShopMonthlyPricePaise: null,
        extraShopAnnualPricePaise: null, customerTermsVersion: 'v1', refundPolicyVersion: 'v1',
        complete: true, versionId: account, version: 1, versionNumber: 1, status: 'draft', currency: 'INR',
        negotiationReason: null, missing: [], updatedAt: '2028-01-31T04:33:00Z',
      },
    }], nextCursor: null } });
    if (path === '/api/admin/trial-policy/draft') return route.fulfill({ json: { draft: null } });
    if (path === '/api/admin/catalogue/history') return route.fulfill({ json: { items: [], nextCursor: null } });
    if (path === '/api/admin/auth/bootstrap/enrollment/mfa') return route.fulfill({ json: { requestToken: 'fixture' } });
    if (path === '/api/admin/auth/bootstrap/enrollment/mfa/start') return route.fulfill({ json: {
      setupSecret: 'JBSWY3DPEHPK3PXP', otpauthUri: 'otpauth://totp/Provider:fixture@example.com?secret=JBSWY3DPEHPK3PXP',
    } });
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });
}


export async function installEmptyFinanceFixture(page: Page): Promise<void> {
  const finance = fixtures[0];
  const counts = Object.fromEntries(Object.keys(finance.counts).map(key => [key, 0]));
  await page.route('**/api/admin/attention/finance**', route => route.fulfill({
    json: { ...finance, counts, items: [], nextCursor: null },
  }));
}
