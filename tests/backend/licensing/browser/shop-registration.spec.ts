import { requiredValue } from './required-value';
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { createOwner, origin as admin, signIn } from './admin-recovery-fixture';
import { evidence, merchant } from './entitlement-browser-fixture';

// eslint-disable-next-line max-lines-per-function -- Keep the ordered journey in one browser session and trace.
test('@registration an owner creates a shop and the onboarding operator chooses it by name', async ({ browser, page }) => {
  // Capture the actual browser socket so the test can interrupt the transport between two committed updates.
  await page.addInitScript(() => {
    const NativeSocket = window.WebSocket;
    window.WebSocket = class extends NativeSocket {
      constructor(url: string | URL, protocols?: string | string[]) {
        super(url, protocols);
        if (new URL(url.toString(), location.href).pathname === '/api/admin/live/registered-shops')
          document.addEventListener('disconnect-registration-test', () => this.close(), { once: true });
      }
    };
  });
  const owner = await signIn(page, await createOwner(page));
  await page.goto(admin + '/registered-shops');
  await expect(page.getByText('Registration read permission is required.')).toBeVisible();
  await page.goto(admin + '/admin-users');
  const roster = await (await page.request.get(admin + '/api/admin/users')).json();
  await changeReader(page, roster.items[0].id, true);
  await expect.poll(async () => (await page.request.get(admin + '/api/admin/auth/session')).status()).toBe(401);
  await signIn(page, owner);
  await page.goto(admin + '/registered-shops');

  await page.getByTestId('registered-shop').click();
  const rows = page.locator('[data-record-id]');
  await expect(rows).toHaveCount(0);
  await expect(page.locator('[aria-busy="true"]')).toHaveCount(0);
  const seller = await browser.newPage();
  await seller.goto(merchant + '/login');
  await seller.locator('#identifier').fill(requiredValue(process.env['ENTITLEMENT_DELIVERY_OWNER_EMAIL']));
  await seller.locator('#password').fill(requiredValue(process.env['ENTITLEMENT_DELIVERY_MERCHANT_PASSWORD']));
  await seller.locator('button[type=submit]').click();
  await seller.locator('#shop-name').fill('Sunrise Market');
  await seller.locator('#shop-address').fill('42 MG Road');
  await seller.locator('#shop-city').fill('Bengaluru');
  await seller.locator('#shop-state').fill('Karnataka');
  await seller.locator('#shop-pincode').fill('560001');
  await seller.locator('#create-shop-state-code').selectOption('29');
  await seller.locator('#create-shop-regime').selectOption('Unregistered');
  await seller.locator('#create-shop-series').fill('R');
  let canonicalId = '';
  let merchantAccess = '';
  // Keep the canonical ID and re-scoped access token in memory for the owner’s later profile updates.
  await seller.route('**/api/shops', async route => {
    if (route.request().method() !== 'POST') return route.fallback();
    const response = await route.fetch();
    expect(response.ok()).toBeTruthy();
    const created = await response.json();
    canonicalId = created.activeShopId;
    merchantAccess = created.accessToken;
    await route.fulfill({ response });
  });
  await seller.getByRole('button', { name: 'Create Shop', exact: true }).click();
  await expect(seller).toHaveURL(/\/shops\/setup$/);
  await expect(rows.first()).toHaveAttribute('data-record-id', canonicalId, { timeout: 25000 });
  await page.getByRole('button', { name: /Sunrise Market · Bengaluru · SHP-/ }).press('Enter');
  await expect(page.getByTestId('registered-shop-summary').getByRole('heading')).toHaveText('Sunrise Market');
  await expect(page.getByTestId('registered-shop-summary')).toContainText('Bengaluru · SHP-');
  await expect(page.getByTestId('registered-shop')).toHaveJSProperty('value', canonicalId);
  await page.screenshot({ path: join(evidence, 'registered-shop-desktop.png') });
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByTestId('registered-shop-summary')).toBeVisible();
  await page.screenshot({ path: join(evidence, 'registered-shop-mobile.png') });

  await seller.reload();
  await seller.getByRole('button', { name: 'Switch active shop' }).click();
  await expect(seller.getByRole('menuitem', { name: /Sunrise Market/ })).toContainText('Registration acknowledged');
  await seller.screenshot({ path: join(evidence, 'merchant-registration.png') });
  await page.getByTestId('registered-shop').click();
  const filter = page.getByRole('searchbox');
  await filter.fill('Sunrise');
  await expect(rows.first()).toContainText('Sunrise Market');
  const rename = async (name: string) => {
    const updated = await seller.request.put(merchant + '/api/shops/' + canonicalId, {
      headers: { Authorization: 'Bearer ' + merchantAccess },
      data: { name, city: 'Bengaluru', state: 'Karnataka', address: '42 MG Road', pincode: '560001' },
    });
    expect(updated.status()).toBe(200);
  };
  await rename('Sunrise East');
  await expect(rows.first()).toContainText('Sunrise East', { timeout: 25000 });
  await expect(page.getByTestId('registered-shop-summary')).toContainText('Sunrise East');
  await expect(filter).toHaveValue('Sunrise');
  await expect(page.getByTestId('registered-shop')).toHaveAttribute('aria-expanded', 'true');

  await page.context().setOffline(true);
  await page.evaluate(() => document.dispatchEvent(new Event('disconnect-registration-test')));
  await rename('Sunrise Central');
  await expect.poll(async () => {
    const response = await seller.request.get(merchant + '/api/shops/me', { headers: { Authorization: 'Bearer ' + merchantAccess } });
    return (await response.json()).find((item: { shopId: string }) => item.shopId === canonicalId)?.registrationStatus;
  }, { timeout: 25000 }).toBe('Acknowledged');
  await page.context().setOffline(false);
  await expect(rows.first()).toContainText('Sunrise Central', { timeout: 25000 });
  await expect(page.getByTestId('registered-shop-summary')).toContainText('Sunrise Central');
  await expect(filter).toHaveValue('Sunrise');
  await page.screenshot({ path: join(evidence, 'live-registered-shop.png') });

  const administrator = await page.context().newPage();
  await administrator.goto(admin + '/admin-users');
  await changeReader(administrator, roster.items[0].id, false);
  await expect(page.getByTestId('registered-shop-summary')).toHaveCount(0, { timeout: 10000 });
  await expect(rows).toHaveCount(0);
  await administrator.close();
  writeFileSync(join(evidence, 'observations-registration.json'), JSON.stringify({
    selectedShop: canonicalId,
    ownerAcknowledged: true,
    keyboardSelection: true,
    openCreation: true,
    openRename: true,
    reconnect: true,
    revoked: true,
  }));
  await seller.close();
});

async function changeReader(page: Page, adminId: string, enabled: boolean) {
  await page.getByLabel('Administrator', { exact: true }).selectOption(adminId);
  await page.getByRole('checkbox', { name: 'Registered shops reader', exact: true }).setChecked(enabled);
  await page.getByLabel('Reason', { exact: true }).selectOption('responsibilities-changed');
  await page.getByLabel('I confirm these access changes.').check();
  await page.getByRole('button', { name: 'Save administrator access' }).click();
}
