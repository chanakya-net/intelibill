import { expect, test, type Locator, type Page } from '@playwright/test';

import { SHOP_ENDPOINTS } from '../../../src/app/core/auth/auth.constants';
import { mockAuthenticatedShellRequests, mockLoginSuccess } from '../fixtures/auth.fixture';
import { createShellScenario, installShellFixture } from '../fixtures/shell.fixture';
import { mockExternalRequests } from '../support/audit-page';

const gstin = '29ABCDE1234F1ZW';
const lookupId = 'ec6b62b1-75a0-44c6-99ca-a3e2a905cd96';
const registration = {
  lookupId,
  gstin,
  legalName: 'Stationery India LLP',
  tradeName: 'Basavanagudi Stationery',
  status: 'Active',
  taxpayerType: 'Regular',
  address: {
    full: '24, 2nd Main Road, Basavanagudi',
    city: 'Bengaluru',
    district: 'Bengaluru Urban',
    state: 'Karnataka',
    stateCode: '29',
    pincode: '560004',
  },
  eInvoiceEnabled: true,
};

test.beforeEach(async ({ page }) => {
  await mockExternalRequests(page);
});

async function signInForFirstShop(page: Page): Promise<Locator> {
  await mockAuthenticatedShellRequests(page);
  await mockLoginSuccess(page);
  await page.goto('/login');
  await page.locator('#identifier').fill('audit@example.com');
  await page.locator('#password').fill('correct-horse-battery');
  await page.locator('button[type="submit"]').click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('heading', { name: 'Does your shop have a GST number?' })).toBeVisible();
  return dialog;
}

async function openRegisteredLookup(dialog: Locator): Promise<void> {
  await dialog.getByTestId('create-gst-registered').check();
  await dialog.getByTestId('create-gst-continue').click();
  await expect(dialog.locator('#create-shop-lookup-gstin')).toBeVisible();
}

async function submitShop(page: Page, dialog: Locator) {
  const request = page.waitForRequest((candidate) => candidate.url() === SHOP_ENDPOINTS.create && candidate.method() === 'POST');
  await dialog.getByRole('button', { name: 'Create Shop', exact: true }).click();
  return (await request).postDataJSON();
}

test('prefills a first shop and submits only reviewed data with the matching lookup ID', async ({ page }) => {
  let lookupCalls = 0;
  await page.route(SHOP_ENDPOINTS.gstLookup, (route) => {
    expect(route.request().postDataJSON()).toEqual({ gstin });
    if (lookupCalls++ === 0) {
      return route.fulfill({ status: 202, headers: { 'Retry-After': '5' }, json: { retryAfterSeconds: 5 } });
    }
    return route.fulfill({ json: registration });
  });
  await page.route(SHOP_ENDPOINTS.create, (route) => {
    const withLookup = Boolean(route.request().postDataJSON().gstLookupId);
    return withLookup
      ? route.fulfill({ status: 409, json: { code: 'Shop.GstLookupExpired' } })
      : route.fulfill({ status: 422, json: { code: 'UiAudit.ShopCreationRefused' } });
  });

  const dialog = await signInForFirstShop(page);
  await openRegisteredLookup(dialog);
  await page.clock.install();
  await dialog.locator('#create-shop-lookup-gstin').fill(gstin.toLowerCase());
  const find = dialog.getByTestId('create-gst-find');
  const countdown = dialog.getByRole('timer');
  await find.click();
  await expect(countdown).toContainText('Try again in 5 seconds.');
  await expect(find).toBeDisabled();

  await page.clock.fastForward(2_000);
  await expect(countdown).toContainText('Try again in 3 seconds.');
  await page.clock.fastForward(5_000);
  await expect(countdown).toHaveCount(0);
  await expect(find).toBeEnabled();
  expect(lookupCalls).toBe(1);
  await find.click();

  await expect(dialog.getByTestId('create-gst-prefill')).toBeVisible();
  await expect(dialog.locator('#shop-name')).toHaveValue(registration.tradeName);
  await expect(dialog.locator('#shop-address')).toHaveValue(registration.address.full);
  await expect(dialog.locator('#shop-pincode')).toHaveValue(registration.address.pincode);
  await expect(dialog.locator('#shop-contact-person')).toHaveValue('');
  await dialog.locator('#shop-name').fill('Reviewed Stationery');
  await dialog.getByTestId('create-continue-tax').click();

  await expect(dialog.locator('#create-shop-einvoice-source')).toContainText('GST lookup reports e-invoicing is enabled.');
  await expect(dialog.locator('#create-shop-einvoice-input')).toHaveValue('');
  await expect(dialog.getByRole('button', { name: 'Create Shop', exact: true })).toBeDisabled();
  await dialog.locator('#create-shop-einvoice-input').selectOption('BelowThreshold');

  expect(await submitShop(page, dialog)).toMatchObject({
    name: 'Reviewed Stationery',
    gstNumber: gstin,
    gstLookupId: lookupId,
    taxProfile: { legalName: registration.legalName, stateCode: '29', taxRegime: 'Regular', eInvoiceStatus: 'BelowThreshold' },
  });

  await expect(dialog.getByTestId('create-gst-keep-manual')).toBeVisible();
  await dialog.getByTestId('create-gst-keep-manual').click();
  await expect(dialog.locator('#create-shop-einvoice-source')).toHaveCount(0);
  const manual = await submitShop(page, dialog);
  expect(manual.name).toBe('Reviewed Stationery');
  expect(manual).not.toHaveProperty('gstLookupId');
});

test('offers manual entry after an unavailable GST lookup', async ({ page }) => {
  await page.route(SHOP_ENDPOINTS.gstLookup, (route) =>
    route.fulfill({ status: 503, json: { code: 'Shop.GstLookupUnavailable' } }),
  );

  const dialog = await signInForFirstShop(page);
  await openRegisteredLookup(dialog);
  await dialog.locator('#create-shop-lookup-gstin').fill(gstin);
  await dialog.getByTestId('create-gst-find').click();

  await expect(dialog.getByRole('alert')).toContainText('GST lookup is unavailable.');
  await dialog.getByTestId('create-gst-manual').click();
  await expect(dialog.locator('#shop-name')).toHaveValue('');
  await expect(dialog.getByTestId('create-gst-prefill')).toHaveCount(0);
});

test('goes directly to manual details for a shop without GST registration', async ({ page }) => {
  let lookupCalls = 0;
  await page.route(SHOP_ENDPOINTS.gstLookup, (route) => {
    lookupCalls++;
    return route.fulfill({ json: registration });
  });

  const dialog = await signInForFirstShop(page);
  await dialog.getByTestId('create-gst-unregistered').check();
  await dialog.getByTestId('create-gst-continue').click();
  await expect(dialog.locator('#shop-name')).toHaveValue('');
  await expect(dialog.locator('#create-shop-lookup-gstin')).toHaveCount(0);
  for (const [id, value] of Object.entries({
    'shop-name': 'Manual Shop',
    'shop-address': '42 MG Road',
    'shop-city': 'Bengaluru',
    'shop-state': 'Karnataka',
    'shop-pincode': '560001',
  })) {
    await dialog.locator('#' + id).fill(value);
  }
  await dialog.getByTestId('create-continue-tax').click();
  await expect(dialog.locator('[data-regime="Unregistered"]')).toHaveAttribute('aria-checked', 'true');
  expect(lookupCalls).toBe(0);
});

test('uses the same GST start and lookup flow when adding another shop', async ({ page }) => {
  const scenario = createShellScenario({ role: 'Owner' });
  await installShellFixture(page, scenario);
  await page.route(SHOP_ENDPOINTS.gstLookup, (route) => {
    expect(route.request().postDataJSON()).toEqual({ gstin });
    return route.fulfill({ json: registration });
  });
  await page.route(SHOP_ENDPOINTS.create, (route) =>
    route.fulfill({ status: 422, json: { code: 'UiAudit.ShopCreationRefused' } }),
  );

  await page.goto('/shops/settings');
  await page.getByRole('button', { name: 'Add Shop', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('heading', { name: 'Does your shop have a GST number?' })).toBeVisible();
  await expect(dialog.getByTestId('create-step-gst')).toBeVisible();

  await openRegisteredLookup(dialog);
  await dialog.locator('#create-shop-lookup-gstin').fill(gstin);
  await dialog.getByTestId('create-gst-find').click();

  await expect(dialog.getByTestId('create-gst-prefill')).toBeVisible();
  await expect(dialog.locator('#shop-name')).toHaveValue(registration.tradeName);
  await dialog.getByTestId('create-continue-tax').click();
  await dialog.locator('#create-shop-einvoice-input').selectOption('BelowThreshold');

  expect(await submitShop(page, dialog)).toMatchObject({
    name: registration.tradeName,
    gstNumber: gstin,
    gstLookupId: lookupId,
    taxProfile: { legalName: registration.legalName, stateCode: '29', taxRegime: 'Regular', eInvoiceStatus: 'BelowThreshold' },
  });
});
