import { requiredValue } from '../helpers/required-value';
import { serveChoices, selectFixture } from './record-picker-fixture';
import { resolve } from 'node:path';
import { expect, test } from '@playwright/test';
import { startStaticServer } from './static-server';
import { seedPalette } from './palette-matrix.fixture';
import { expectContrastAtLeast } from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';

const account = 'b1111111-1111-4111-8111-111111111111';
const other = 'b2222222-2222-4222-8222-222222222222';
const shopId = 'b5555555-5555-4555-8555-555555555555';
const otherShop = 'b6666666-6666-4666-8666-666666666666';
const evaluatedAt = '2026-11-22T04:00:00Z';
const device = (over: object) => ({
  shopId, shopName: 'Counter Shop', deviceRef: 'ab'.repeat(32), lastContactAt: '2026-11-21T06:30:00.000123Z',
  lastSynchronizedAt: '2026-11-21T06:30:00.000123Z', lastPermitIssuedAt: '2026-11-21T04:00:00Z', outstanding: true,
  knownPermitEnd: '2026-11-23T03:59:59.999999Z', outstandingPermits: 1, limit: 'VerificationFreshness',
  accountRevision: 2, shopRevision: 3, authorityVerifiedAt: '2026-11-21T03:59:59.999999Z', ...over,
});
const notification = {
  jobId: 'notice-1', scopeKind: 'Account', scopeId: account, audience: 'CommercialBillingRole',
  purpose: 'PaidRenewalReminder', sourceKind: 'Paid', sourceId: account, sourceRevision: 'v1:abc',
  threshold: 'PaidMinus7Days', status: 'Scheduled', isDue: true, dueAt: evaluatedAt,
  effectiveDeadlineAt: '2026-11-29T04:00:00Z', timeZone: 'Asia/Kolkata', locale: 'en-IN',
  allowedChannels: ['InApp', 'Email'], templateKey: 'notice.paid.minus7', guidanceCode: 'PaidRenewalDue',
  coveredShopCount: 1, paymentDoesNotLiftSuspension: false, plannedAt: evaluatedAt, commercial: null,
};
const ended = device({ deviceRef: 'cd'.repeat(32), shopId: otherShop, shopName: 'Back Office Shop', outstanding: false,
  outstandingPermits: 0, knownPermitEnd: '2026-11-22T04:00:00Z', lastSynchronizedAt: null, lastContactAt: '2026-11-20T04:00:00Z',
  lastPermitIssuedAt: '2026-11-20T04:00:00Z', limit: 'LicenceEnd' });

// The provider session and HTTP facts are fixtures; the Angular assets are the actual production build.
// This proves what the built panel shows for those facts, not what a live provider or device would report.
for (const width of [1440, 390]) {
  // eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
  test(`device permission panel at ${width}px`, async ({ page }, info) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    const problems: string[] = [];
    const reads: URL[] = [];
    const statusOrClosureCalls: string[] = [];
    let capabilities = ['support'];
    page.on('console', message => {
      if (message.type() === 'error') problems.push(message.text());
    });
    page.on('pageerror', error => problems.push(error.message));
    try {
      await page.setViewportSize({ width, height: 860 });
      await seedPalette(page, 'lagoon', 'light');
      await page.route('**/api/admin/auth/session', route => route.fulfill({ json: {
        adminId: 'b3333333-3333-4333-8333-333333333333', sessionId: 'b4444444-4444-4444-8444-444444444444',
        capabilities, accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      } }));
      await page.route('**/api/admin/accounts/*/status', route => {
        statusOrClosureCalls.push(route.request().url());
        return route.fulfill({ json: { evaluatedAt, nextCursor: null,
          items: new URL(route.request().url()).pathname.includes(other) ? [] : [{ coveredShopCount: 2, coveredShops: [
            { shopId, shopName: 'Counter Shop' }, { shopId: otherShop, shopName: 'Back Office Shop' }],
          status: { termId: 'b7777777-7777-4777-8777-777777777777', state: 'Active', evidenceState: 'Complete', basis: 'Paid',
            billingPeriod: 'Month', timeZone: 'Asia/Kolkata', startsAt: '2026-11-01T00:00:00Z', paidThrough: '2026-12-01T00:00:00Z',
            graceEndsAt: null, accessEndsAt: '2026-12-01T00:00:00Z', nextDeadline: '2026-12-01T00:00:00Z', nextPeriodEndsAt: null,
            coverageMode: 'Grouped', purchasedCapacity: 2, memberAllowance: 5, sourceReference: null, developmentFixture: true,
            commercial: null } }] } });
      });
      await page.route('**/api/admin/accounts/*/closures', route => {
        statusOrClosureCalls.push(route.request().url());
        return route.fulfill({ json: [] });
      });
      await page.route('**/api/admin/accounts/*/notifications**', route => {
        statusOrClosureCalls.push(route.request().url());
        const target = new URL(route.request().url()).pathname.includes(other) ? other : account;
        return route.fulfill({
          json: {
            schemaVersion: 1,
            accountId: target,
            evaluatedAt,
            commercialIncluded: capabilities.includes('billing') || capabilities.includes('licensing-manager'),
            items: target === account ? [notification] : [],
            nextCursor: null,
          },
        });
      });
      await page.route('**/api/admin/accounts/*/device-permits**', route => {
        const url = new URL(route.request().url());
        reads.push(url);
        expect(route.request().method()).toBe('GET');
        if (url.pathname.includes(other))
          return route.fulfill({ json: { accountId: other, evaluatedAt, disconnectedQueues: 'Unknown', observedSince: null,
            devices: [], nextCursor: null } });
        const shop = url.searchParams.get('shop');
        return route.fulfill({ json: { accountId: account, evaluatedAt, disconnectedQueues: 'Unknown',
          observedSince: '2026-11-20T04:00:00Z', devices: [device({}), ended].filter(row => !shop || row.shopId === shop),
          nextCursor: null, invoiceNumber: 'A/2627/000042', customerName: 'private-customer', deviceId: 'private-device' } });
      });

      await serveChoices(page, [account, other], [], true);

      await page.goto(server.origin + '/accounts');
      const entry = page.locator('#status-account');
      const read = page.getByRole('button', { name: 'Read access status' });
      await selectFixture(entry, account);
      await read.click();
      if (width <= 640) {
        await page.getByRole('combobox', { name: 'Account inspection sections' }).selectOption('devices');
      } else {
        await page.getByRole('tab', { name: 'Devices & Notices' }).click();
      }
      const panel = page.getByTestId('device-permit-panel');
      await expect(panel.getByTestId('device-permit-device')).toHaveCount(2);
      await expectContrastAtLeast(panel.locator('.device-facts dt').first(), 4.5, 'device permission label');
      const notificationRow = page.getByTestId('provider-notification-row');
      await expect(notificationRow).toHaveCount(1);
      await expectContrastAtLeast(notificationRow.locator('.notif-facts dt').first(), 4.5, 'notification label');
      await expectContrastAtLeast(notificationRow.locator('.notif-card__sep'), 4.5, 'notification separator');

      // Exact end and remaining time come from the server's evaluation instant; the upload time is its own fact.
      await expect(panel.getByTestId('device-permit-end')).toHaveText([
        /23 Nov 2026, 09:29:59\.999999 IST · 23 h 59 min remaining at evaluation/,
        /No known outstanding permission; last ended 22 Nov 2026, 09:30:00 IST/,
      ]);
      await expect(panel.getByTestId('device-permit-sync')).toHaveText(['21 Nov 2026, 12:00:00.000123 IST', 'None observed']);
      await expect(panel.getByTestId('device-permit-issued')).toHaveText(['21 Nov 2026, 09:30:00 IST', '20 Nov 2026, 09:30:00 IST']);
      await expect(panel.getByTestId('device-permit-state')).toHaveText(['Permission outstanding', 'No known outstanding permission']);
      await expect(panel.getByTestId('device-permit-queue')).toHaveText(['Unknown', 'Unknown']);
      await expect(panel.getByTestId('device-permit-since')).toContainText('Reporting for this account began 20 Nov 2026, 09:30:00 IST');

      // Observed, not observed and unknown are separate, and nothing claims instant revocation.
      await expect(panel.getByTestId('device-permit-observed')).toContainText("merchant service's clock");
      await expect(panel.getByTestId('device-permit-not-observed')).toContainText('Whether a device is connected now');
      await expect(panel.getByTestId('device-permit-unknown')).toContainText('does not mean its queue is empty');
      await expect(panel.getByTestId('device-permit-revocation')).toContainText('does not revoke permission already issued');
      await expect(panel.getByText(/private-customer|private-device|A\/2627/)).toHaveCount(0);
      await expect(panel.getByRole('button')).toHaveCount(0);
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      await page.screenshot({ path: info.outputPath('device-permits.png'), fullPage: true });

      // Shop scope: the filter asks the server for that shop only.
      await panel.getByLabel('Shop').selectOption(otherShop);
      await expect(panel.getByTestId('device-permit-device')).toHaveCount(1);
      await expect(panel.getByTestId('device-permit-device')).toContainText('Back Office Shop');
      expect(requiredValue(reads.at(-1)).searchParams.get('shop')).toBe(otherShop);

      // Account scope: another account shows none of the first account's devices, and absence is not proof.
      await selectFixture(entry, other);
      await read.click();
      await expect(panel.getByTestId('device-permit-empty')).toContainText('This is not proof that no offline permission is outstanding');
      await expect(panel.getByTestId('device-permit-device')).toHaveCount(0);
      await expect(page.getByText('Counter Shop')).toHaveCount(0);
      await page.screenshot({ path: info.outputPath('no-evidence.png'), fullPage: true });

      // Capability: a Billing-only session never renders the panel and never asks for device permission.
      capabilities = ['billing'];
      const before = reads.length;
      await page.reload();
      await selectFixture(page.locator('#status-account'), account);
      await page.getByRole('button', { name: 'Read access status' }).click();
      await expect(page.getByTestId('device-permit-panel')).toHaveCount(0);
      expect(reads.length).toBe(before);
      if (width <= 640) {
        await page.getByRole('combobox', { name: 'Account inspection sections' }).selectOption('overview');
      } else {
        await page.getByRole('tab', { name: 'Status & Shops' }).click();
      }
      await expect(page.getByText('Counter Shop').first()).toBeVisible();
      await expect(page.getByTestId('device-permit-panel')).toHaveCount(0);
      expect(reads.length).toBe(before);

      // Capability: a Security-Administrator-only session navigates from landing to device permissions,
      // reads and filters devices, and never requests /status or /closures.
      capabilities = ['security-administrator'];
      const statusCallsBefore = statusOrClosureCalls.length;
      await serveChoices(page, [account, other], [], true);
      await page.goto(server.origin + '/');
      await expect(page.getByRole('link', { name: 'Account access status' })).toHaveCount(0);
      await page.getByRole('region', { name: 'Start here' }).getByRole('link', { name: 'Device permissions' }).click();
      await expect(page).toHaveURL(server.origin + '/accounts');
      await expect(page.getByTestId('device-permits-only-notice')).toBeVisible();
      await selectFixture(page.locator('#status-account'), account);
      await page.getByRole('button', { name: 'Read device permission' }).click();
      await expect(panel.getByTestId('device-permit-device')).toHaveCount(2);
      await expect(page.getByTestId('provider-term')).toHaveCount(0);
      await panel.getByLabel('Shop').selectOption(otherShop);
      await expect(panel.getByTestId('device-permit-device')).toHaveCount(1);
      await expect(panel.getByTestId('device-permit-device')).toContainText('Back Office Shop');
      expect(statusOrClosureCalls.length).toBe(statusCallsBefore);
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      await page.screenshot({ path: info.outputPath('security-admin-device-permits.png'), fullPage: true });
      expect(problems).toEqual([]);
    } finally {
      await server.close();
    }
  });
}
