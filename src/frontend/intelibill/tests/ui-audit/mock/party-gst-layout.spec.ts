import { expect, test, type Locator } from '@playwright/test';

import type { GstLookupResult } from '../../../src/app/shared/gst/gst-registration-lookup.models';
import { mockExternalRequests, waitForStablePage } from '../support/audit-page';

const tradeName = 'Basavanagudi Stationery';
const registration: GstLookupResult = {
  lookupId: 'ec6b62b1-75a0-44c6-99ca-a3e2a905cd96',
  gstin: '29ABCDE1234F1ZW',
  legalName: 'Stationery India LLP',
  tradeName,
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

for (const party of ['Customer', 'Supplier'] as const) {
  test(`keeps ${party.toLowerCase()} GST actions and controls aligned after prefill`, async ({ page }) => {
    const partyType = party.toLowerCase();
    await mockExternalRequests(page, { authenticated: true });
    await page.route('**/api/parties/gst-lookup', async (route) => {
      expect(route.request().postDataJSON()).toEqual({ gstin: registration.gstin, partyType });
      await route.fulfill({ json: registration });
    });

    await page.goto(`/${partyType}s`);
    await waitForStablePage(page);
    await page.getByRole('button', { name: `Add ${party}`, exact: true }).click();
    const dialog = page.getByRole('dialog', { name: `Add ${party}` });
    await dialog.getByTestId('create-gst-registered').check();
    await dialog.getByTestId('create-gst-continue').click();
    await dialog.getByRole('textbox', { name: 'GSTIN' }).fill(registration.gstin);
    await dialog.getByTestId('create-gst-find').click();
    await expect(dialog.getByRole('textbox', { name: 'Name', exact: true })).toHaveValue(tradeName);

    const status = dialog.getByText('Details filled from GST registration', { exact: true });
    const lookup = dialog.getByRole('button', { name: 'Look up GSTIN again' });
    await expect(status).toBeVisible();
    await expect(lookup).toBeVisible();
    await expectCompactAction(dialog, status, lookup);

    const counterpart = dialog.getByRole('checkbox', {
      name: party === 'Customer' ? 'Also add as a supplier' : 'Also add as a customer',
    });
    await counterpart.scrollIntoViewIfNeeded();
    const label = counterpart.locator('..').locator('span, label');
    const checkboxBox = await requireBox(counterpart);
    const labelBox = await requireBox(label);
    expect(labelBox.x - checkboxBox.x - checkboxBox.width).toBeGreaterThan(4);
    expect(Math.abs(checkboxBox.y - labelBox.y)).toBeLessThan(6);

    if (party === 'Customer') {
      const limit = dialog.getByRole('spinbutton', { name: 'Credit Limit' });
      const paddingStart = await limit.evaluate((element) => parseFloat(getComputedStyle(element).paddingInlineStart));
      const limitBox = await requireBox(limit);
      const prefixBox = await requireBox(limit.locator('..').getByText('₹', { exact: true }));
      expect(limitBox.x + paddingStart).toBeGreaterThan(prefixBox.x + prefixBox.width);
    }

    await counterpart.check();
    await expect(counterpart).toBeChecked();
    await expect(dialog.getByRole('switch', { name: 'Is Active' })).toBeChecked();
    await lookup.click();
    await expect(dialog.getByRole('textbox', { name: 'GSTIN' })).toHaveValue(registration.gstin);
  });
}

async function expectCompactAction(dialog: Locator, status: Locator, lookup: Locator): Promise<void> {
  const dialogBox = await requireBox(dialog);
  const lookupBox = await requireBox(lookup);
  expect(lookupBox.width).toBeLessThan(dialogBox.width * 0.75);
  expect(await dialog.evaluate((element) => element.scrollWidth)).toBeLessThanOrEqual(Math.ceil(dialogBox.width));
  if (dialogBox.width > 640) {
    const statusBox = await requireBox(status);
    expect(lookupBox.x).toBeGreaterThan(statusBox.x + statusBox.width);
    expect(Math.abs(lookupBox.y - statusBox.y)).toBeLessThan(lookupBox.height);
  }
}

async function requireBox(locator: Locator) {
  const box = await locator.boundingBox();
  if (box === null) {
    throw new Error(`Expected a visible box for ${locator}`);
  }
  return box;
}
