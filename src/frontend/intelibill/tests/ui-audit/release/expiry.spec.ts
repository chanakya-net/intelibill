import { requiredValue } from '../../helpers/required-value';
import { test, expect, type Locator, type Page } from '@playwright/test';
import { resolve } from 'node:path';
import { mkdir } from 'node:fs/promises';
import { session, SHOP_A, startPurchaseReceivingServer } from './purchase-receiving-server';
import { json } from './expiry-data.fixture';
import { fixtures } from './expiry-routes.fixture';
import {
  OUTPUT,
  capture,
  checkDispositionRecovery,
  checkSaleWarnings,
  checkReceiptDates,
  checkReturnPreview,
  checkPolicyReadiness,
  checkExpiredRelease,
  installItemRoute,
  checkNewProduct,
  seedExpirySnapshot,
} from './expiry-workflows.helpers';

// Built UI checks use routed API fixtures; worker-owned fetches bypass those routes.
test.use({ serviceWorkers: 'block' });

for (const width of [1440, 390]) {
  test(`expiry operator workflows at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    page.setDefaultTimeout(12000);
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    try {
      await checkDispositionRecovery(page, server, width, controls);
      await checkSaleWarnings(page, server, width);
      await checkReceiptDates(page, server, width);
      await checkReturnPreview(page, server, width);
      await checkPolicyReadiness(page, server, width, controls);
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`fully quarantined corrected-date Release at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.fullyQuarantined = true;
    controls.dispositionMode = 'release';
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const dialog = page.locator('.cdk-overlay-pane.batch-disposition-dialog [role="dialog"]');
      const holdSelect = dialog.getByRole('combobox', {
        name: 'Original quarantine event',
        exact: true,
      });
      const holdValue = await holdSelect
        .locator('option', { hasText: 'Customer return' })
        .getAttribute('value');
      await holdSelect.selectOption(requiredValue(holdValue));
      const actionSelect = dialog.getByRole('combobox', { name: 'Action', exact: true });
      await expect(
        actionSelect.locator('option', { hasText: 'Release hold' }),
      ).toBeEnabled();
      await actionSelect.selectOption({ label: 'Release hold' });
      await dialog
        .getByLabel('Reason (required, up to 500 characters)')
        .fill('Audited corrected date');
      await capture(page, { path: `${OUTPUT}/${width}-release-fully-quarantined.png` });
      await dialog.getByRole('button', { name: 'Record action', exact: true }).click();
      await expect.poll(() => controls.posts.length).toBe(1);
      expect(controls.posts[0]).toMatchObject({
        action: 'Release',
        quantity: 1,
        expectedVersion: 8,
        quarantineChangeId: 'root-held',
        reason: 'Audited corrected date',
      });
      // The owning inventory page closes a successful action; reopen its freshly loaded history.
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const savedRelease = dialog.locator('li').filter({ hasText: 'Audited corrected date' });
      await expect(savedRelease).toContainText('Release hold · 1');
      await expect(savedRelease).toContainText('Customer return · No expiry date');
      await expect(savedRelease).not.toContainText('2099-12-31');
      await expect(savedRelease).toContainText('Audited corrected date');
      await expect(
        dialog.locator('.stock-summary > div').filter({ hasText: 'Quarantined' }).locator('strong'),
      ).toHaveText('2');
      await dialog
        .locator('li')
        .filter({ hasText: 'Audited corrected date' })
        .scrollIntoViewIfNeeded();
      await capture(page, { path: `${OUTPUT}/${width}-release-saved.png` });
      await checkExpiredRelease(page, width, dialog, controls);
    } finally {
      await server.close();
    }
  });
}

async function openDisposition(page: Page): Promise<Locator> {
  await page
    .getByRole('button', { name: 'Quarantine and history', exact: true })
    .filter({ visible: true })
    .first()
    .click();
  return page.locator('.cdk-overlay-pane.batch-disposition-dialog [role="dialog"]');
}

async function selectDispositionHold(dialog: Locator): Promise<Locator> {
  const holdSelect = dialog.getByRole('combobox', {
    name: 'Original quarantine event',
    exact: true,
  });
  const holdValue = await holdSelect
    .locator('option', { hasText: 'Customer return' })
    .getAttribute('value');
  await holdSelect.selectOption(requiredValue(holdValue));
  return dialog.getByRole('combobox', { name: 'Action', exact: true });
}

const tradingEndedMessage = 'This shop’s trading access has ended.';

async function verifyRestrictedDisposal(
  page: Page,
  width: number,
  posts: Record<string, unknown>[],
) {
  const dialog = await openDisposition(page);
  const actionSelect = await selectDispositionHold(dialog);
  await expect(actionSelect.locator('option', { hasText: 'Release hold' })).toBeDisabled();
  await expect(dialog.getByRole('status')).toContainText(tradingEndedMessage);
  expect(posts).toHaveLength(0);
  await actionSelect.selectOption({ label: 'Dispose as stock loss' });
  await dialog.getByLabel('Reason (required, up to 500 characters)').fill('Discarded held stock');
  const post = dialog.getByRole('button', { name: 'Record action', exact: true });
  await expect(post).toBeEnabled();
  await capture(page, { path: `${OUTPUT}/${width}-licence-disposal-eligible.png` });
  await post.click();
  await expect.poll(() => posts.length).toBe(1);
  expect(posts[0]).toMatchObject({
    action: 'Dispose',
    quantity: 1,
    expectedVersion: 8,
    quarantineChangeId: 'root-held',
    reason: 'Discarded held stock',
  });
  await openDisposition(page);
  await expect(dialog.locator('li').filter({ hasText: 'Discarded held stock' })).toContainText(
    'Dispose as stock loss · 1',
  );
  await expect(dialog.locator('.stock-summary strong')).toHaveText(['2', '2', '0']);
  await capture(page, { path: `${OUTPUT}/${width}-licence-disposal-saved.png` });
}

async function verifyReleaseRefusal(page: Page, width: number, posts: Record<string, unknown>[]) {
  const dialog = await openDisposition(page);
  const actionSelect = await selectDispositionHold(dialog);
  await actionSelect.selectOption({ label: 'Release hold' });
  await dialog.getByLabel('Reason (required, up to 500 characters)').fill('Audited supplier date');
  const post = dialog.getByRole('button', { name: 'Record action', exact: true });
  await post.click();
  await expect(dialog.getByRole('alert')).toContainText(tradingEndedMessage);
  await expect(dialog).not.toContainText('INTERNAL_DO_NOT_DISPLAY');
  await expect(post).toBeDisabled();
  expect(posts.map((row) => row['action'])).toEqual(['Dispose', 'Release']);
  await capture(page, { path: `${OUTPUT}/${width}-licence-release-refused.png` });
}

for (const width of [1440, 390]) {
  test(`restricted quarantine disposition at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.fullyQuarantined = true;
    controls.dispositionMode = 'dispose';
    controls.tradingAuthority = 'expired';
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await verifyRestrictedDisposal(page, width, controls.posts);

      controls.tradingAuthority = 'active';
      controls.dispositionMode = 'licence-refusal';
      await page.reload();
      await verifyReleaseRefusal(page, width, controls.posts);
    } finally {
      await server.close();
    }
  });
}

// Retained old catalogs and expired evidence are future-use refusals, never a rewrite of issued work.
for (const width of [1440, 390]) {
  test(`offline expiry refresh guidance at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    await fixtures(page);
    await page.route('**/api/ping*', (route) => json(route, { code: 'Offline' }, 503));
    const refresh =
      'Refresh the complete expiry catalog online before issuing a new invoice. Existing issued invoices stay recoverable.';
    try {
      await page.goto(`${server.origin}/sales/new`);
      for (const mode of ['legacy', 'invalidated', 'expired', 'valid'] as const) {
        await page.evaluate(seedExpirySnapshot, { shopId: SHOP_A, mode });
        await page.reload();
        await page
          .getByPlaceholder('Search products', { exact: true })
          .fill(mode === 'valid' ? 'ABSENT' : 'MILK');
        await page.getByRole('button', { name: /Search$/ }).click();
        if (mode === 'valid') {
          await expect(
            page.getByText('No available batches found for this barcode.', { exact: true }),
          ).toBeVisible();
          await expect(page.getByText(refresh, { exact: true })).toHaveCount(0);
        } else {
          await expect(page.getByText(refresh, { exact: true })).toBeVisible();
          await expect(
            page.getByText('No available batches found for this barcode.', { exact: true }),
          ).toHaveCount(0);
          if (mode === 'expired') {
            await expect(page.getByRole('button', { name: /OFFLINE-LOT/ })).toHaveAttribute(
              'aria-disabled',
              'true',
            );
            await expect(
              page.locator('.batch-option-price p').filter({ hasText: /^Available$/ }),
            ).toHaveCount(0);
            const layout = await page.locator('.batch-option').evaluate((element) => {
              const id = element.querySelector<HTMLElement>('.batch-option-id');
      if (!id) throw new Error('Missing batch option ID.');
              return {
                overflow: element.scrollWidth - element.clientWidth,
                nameLines:
                  id.getBoundingClientRect().height / parseFloat(getComputedStyle(id).lineHeight),
              };
            });
            expect(
              layout.overflow,
              'refresh, physical and available text must fit the lot card',
            ).toBeLessThanOrEqual(1);
            expect(
              layout.nameLines,
              'lot identity must remain readable beside refresh guidance',
            ).toBeLessThanOrEqual(2);
          }
          await expect(page.getByRole('button', { name: /Add to Cart$/ })).toHaveCount(0);
        }
        await capture(page, { path: `${OUTPUT}/${width}-offline-${mode}.png`, fullPage: true });
      }
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`product expiry settings fit the existing forms at ${width}px`, async ({ page }) => {
    page.setDefaultTimeout(12000);
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await mkdir(OUTPUT, { recursive: true });
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    await fixtures(page);
    await installItemRoute(page);
    try {
      await page.goto(`${server.origin}/inventory`);
      await checkNewProduct(page, width);
      await page
        .getByRole('button', { name: 'Edit', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const editor = page.locator('.cdk-overlay-pane.edit-item-dialog');
      const form = editor.locator('app-expiry-policy-form');
      const productSections = editor.locator('.product-form__section');
      await expect(productSections).toHaveCount(2);
      const sections = await productSections.evaluateAll((elements) =>
        elements.map((element) => {
          const { left, right, top, bottom } = element.getBoundingClientRect();
          return { left, right, top, bottom };
        }),
      );
      if (width > 680) {
        expect(sections[0].top).toBe(sections[1].top);
        expect(sections[1].left).toBeGreaterThan(sections[0].right);
      } else {
        expect(sections[0].left).toBe(sections[1].left);
        expect(sections[1].top).toBeGreaterThan(sections[0].bottom);
      }
      await expect(editor.locator('.stock-display')).toContainText('10 kg');
      await expect(editor.getByRole('button', { name: 'Save product', exact: true })).toBeVisible();
      const disclosure = form.locator('summary');
      await expect(disclosure).toContainText('Using shop policy');
      await expect(form.getByLabel('Use the shop policy', { exact: true })).toBeHidden();
      await disclosure.focus();
      await page.keyboard.press('Enter');
      await form.getByLabel('Use the shop policy', { exact: true }).uncheck();
      await expect(disclosure).toContainText('Using shop policy');
      await form
        .getByRole('combobox', { name: 'Expiry rule', exact: true })
        .selectOption({ label: 'Block expired goods' });
      await form.getByLabel('Near-expiry warning days (0–365)').fill('14');
      await form
        .getByLabel('Reason (required, up to 500 characters)')
        .fill('Item-specific expiry rule');
      expect(await form.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
      await form.scrollIntoViewIfNeeded();
      await capture(page, { path: `${OUTPUT}/${width}-edit-item-policy.png` });
      const request = page.waitForRequest(
        (r) => r.method() === 'PUT' && r.url().endsWith('/expiry-policies/items/item-one'),
      );
      await form.getByRole('button', { name: 'Save expiry policy', exact: true }).click();
      expect((await request).postDataJSON()).toMatchObject({
        expectedCatalogVersion: 3,
        reason: 'Item-specific expiry rule',
        policy: { mode: 'Block', warningDays: 14 },
      });
      await expect(form.getByRole('status')).toContainText('Expiry policy saved');
      await expect(disclosure).toContainText('Product override');
    } finally {
      await server.close();
    }
  });
}

for (const width of [1440, 390]) {
  test(`empty quarantine explains why no action is available at ${width}px`, async ({ page }) => {
    const server = await startPurchaseReceivingServer(
      resolve(__dirname, '../../../dist/INVENTORY/browser'),
    );
    await page.setViewportSize({ width, height: 1000 });
    await page.addInitScript(
      (value) => localStorage.setItem('inventory.auth.session.local', JSON.stringify(value)),
      session(),
    );
    const controls = await fixtures(page);
    controls.noHolds = true;
    try {
      await page.goto(`${server.origin}/inventory/batches`);
      await page
        .getByRole('button', { name: 'Quarantine and history', exact: true })
        .filter({ visible: true })
        .first()
        .click();
      const dialog = page.getByRole('dialog', { name: 'Quarantine and history', exact: true });
      await expect(
        dialog.getByText('No active quarantine holds for this batch.', { exact: false }),
      ).toBeVisible();
      await expect(
        dialog.getByRole('combobox', { name: 'Original quarantine event', exact: true }),
      ).toHaveCount(0);
      await expect(
        dialog.getByRole('textbox', { name: 'Reason (required, up to 500 characters)' }),
      ).toHaveCount(0);
      await expect(dialog.getByRole('button', { name: 'Record action', exact: true })).toHaveCount(
        0,
      );
      await expect(
        dialog.getByRole('button', { name: 'Refresh details', exact: true }),
      ).toBeEnabled();
      await capture(page, { path: `${OUTPUT}/${width}-empty-quarantine.png` });
    } finally {
      await server.close();
    }
  });
}
