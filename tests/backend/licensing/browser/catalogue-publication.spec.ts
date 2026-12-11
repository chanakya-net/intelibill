import { requiredValue } from './required-value';
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { createOwner, signIn, type Enrolled } from './admin-recovery-fixture';

import {
  confirm,
  draftPlan,
  draftTrial,
  enableCatalogue,
  history,
  name,
  nextPublicationOtp,
  openPlans,
  prepare,
  signInMerchant,
} from './catalogue-publication-fixture';

const evidence = requiredValue(process.env['CATALOGUE_PUBLICATION_EVIDENCE']);

async function dropConfirmationAfterCommit(page: Page, account: Enrolled): Promise<Enrolled> {
  const operation = new URL(page.url()).searchParams.get('publication');
  expect(Boolean(operation)).toBe(true);
  await page.route('**/api/admin/plans/*/versions/*/publish', async route => {
    const response = await route.fetch();
    expect(response.status()).toBe(200);
    expect(route.request().postDataJSON().operationKey === operation).toBe(true);
    await route.abort('failed');
  }, { times: 1 });
  const next = await nextPublicationOtp(account);
  await page.locator('#publication-otp').fill(next.code);
  await page.getByLabel('I approve publication of these exact terms.').check();
  await page.getByRole('button', { name: 'Confirm publication' }).click();
  await expect(page.getByRole('alert').filter({ hasText: 'publication outcome is unconfirmed' })).toBeVisible();
  await page.reload();
  await expect(page.getByText('Version published', { exact: true })).toBeVisible();
  expect(new URL(page.url()).searchParams.get('publication') === operation).toBe(true);
  return next.account;
}

// eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
test('publishes a local plan after preview and preserves its immutable version after a successor', async ({ browser }) => {
  const adminContext = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  const merchantContext = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  try {
    const admin = await adminContext.newPage();
    const shop = await merchantContext.newPage();
    await signInMerchant(shop);
    const openedHub = shop.waitForEvent('websocket', {
      predicate: socket => new URL(socket.url()).pathname === '/hubs/billing-updates',
    });
    expect(await openPlans(shop)).toEqual([]);
    await openedHub;
    let latestOffers: Awaited<ReturnType<typeof openPlans>> = [];
    shop.on('response', async response => {
      if (new URL(response.url()).pathname === '/api/billing/plans' && response.ok()) {
        latestOffers = (await response.json()).items;
      }
    });
    await expect(shop.getByText('No plans are available for new purchase.')).toBeVisible();

    let account = await enableCatalogue(admin, await signIn(admin, await createOwner(admin)));
    await draftTrial(admin);
    await expect(await prepare(admin, 'trial policy')).toContainText('14 calendar days');
    account = await confirm(admin, account);
    await admin.getByRole('button', { name: 'Close publication' }).click();
    await draftPlan(admin);
    const preview = await prepare(admin, 'plan');
    for (const term of ['₹1,499.00', '₹14,990.00', '₹399.00', '₹3,990.00', 'trial-local-1',
      'customer-local-1', 'refund-local-1', 'fixture-accounting', 'Asia/Kolkata']) {
      await expect(preview).toContainText(term);
    }
    await expect(shop.getByTestId('published-plan')).toHaveCount(0);
    await admin.getByRole('region', { name: 'Publish catalogue version' }).screenshot({ path: join(evidence, 'admin-preview.png') });
    account = await confirm(admin, account);
    const card = shop.getByTestId('published-plan');
    await expect(card).toHaveCount(1);
    await expect(card).toContainText('Development fixture');
    await expect(card).toContainText('₹14,990.00');
    await expect.poll(() => latestOffers).toMatchObject([{ versionNumber: 1, annualPricePaise: 1499000, membersPerShop: 5,
      developmentFixture: true, paymentConfirmationIsTaxInvoice: false }]);
    await shop.screenshot({ path: join(evidence, 'merchant-v1-mobile.png'), fullPage: true });
    const original = requiredValue((await history(admin)).find(row => row.snapshot.plan?.versionNumber === 1));
    await admin.getByRole('button', { name: 'Close publication' }).click();

    await admin.getByText(name + ' · version 1 · published', { exact: true }).click();
    const version = admin.locator('details').filter({ hasText: name + ' · version 1 · published' });
    await version.getByRole('button', { name: 'Create successor draft' }).click();
    await expect(admin.getByLabel('Annual base price (₹)')).toHaveValue('14990.00');
    await admin.getByLabel('Annual base price (₹)').fill('17990');
    await admin.getByLabel('Members per shop').fill('7');
    const saved = admin.waitForResponse(response => new URL(response.url()).pathname.endsWith('/draft')
      && response.request().method() === 'PUT');
    await admin.getByRole('button', { name: 'Save draft', exact: true }).click();
    const successorSave = await saved;
    expect(successorSave.status()).toBe(200);
    const successorId = (await successorSave.json()).draft.versionId;
    expect(successorId).not.toBe(original.versionId);
    expect(successorSave.request().postDataJSON()).toMatchObject({ expectedVersion: 1, expectedDraftVersionId: successorId });
    await expect(admin.getByText('Draft saved. It is not published and no customer can see it.')).toBeVisible();
    await expect(await prepare(admin, 'plan')).toContainText('₹17,990.00');
    await dropConfirmationAfterCommit(admin, account);

    await expect(card).toContainText('₹17,990.00');
    await expect.poll(() => latestOffers).toMatchObject([{ versionNumber: 2, annualPricePaise: 1799000, membersPerShop: 7,
      developmentFixture: true, paymentConfirmationIsTaxInvoice: false }]);
    await shop.screenshot({ path: join(evidence, 'merchant-v2-mobile.png'), fullPage: true });
    const archived = requiredValue((await history(admin)).find(row => row.versionId === original.versionId));
    expect(archived.status).toBe('retired');
    expect(archived.snapshot).toEqual(original.snapshot);
    await expect(admin.getByText(name + ' · version 1 · retired', { exact: true })).toBeVisible();
    await admin.setViewportSize({ width: 390, height: 844 });
    await admin.getByRole('region', { name: 'Publish catalogue version' }).screenshot(
      { path: join(evidence, 'admin-recovered-mobile.png') }
    );
    await shop.setViewportSize({ width: 1366, height: 900 });
    await shop.screenshot({ path: join(evidence, 'merchant-v2-desktop.png'), fullPage: true });

    writeFileSync(join(evidence, 'observations.json'), JSON.stringify({
      environment: 'Development fixture on loopback, shipping admin and merchant web applications',
      deniedPlatformOwner: 403,
      offersBeforePlanConfirmation: 0,
      liveCatalogueUpdatedWithoutNavigation: true,
      preview: 'INR 1499.00 monthly, 14990.00 annual; three shop slots and five members; pinned trial and policy references',
      version1: { annualPricePaise: 1499000, membersPerShop: 5, fixture: true },
      version2: { annualPricePaise: 1799000, membersPerShop: 7, fixture: true },
      recoveredLostConfirmation: true,
      archivedSnapshotUnchanged: true,
      paymentConfirmationIsTaxInvoice: false,
    }, null, 2));
  } finally {
    await Promise.all([adminContext.close(), merchantContext.close()]);
  }
});
