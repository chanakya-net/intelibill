import { expect, type BrowserContext, type Locator, type Page } from '@playwright/test';
import { readAppearanceStorage } from '../../../../licensing/tests/release/appearance-controls.fixture';
import {
  appearanceTest as test,
  type AppearanceProfileFixture,
} from '../../../../licensing/tests/release/appearance-profile.fixture';

const merchantPaletteKey = 'intelibill.merchant.palette.v1';
const licensingPaletteKey = 'intelibill.licensing.palette.v1';
const unrelatedKey = 'palette-storage-sync.unrelated';

test.use({ licensingBundle: 'build', colorScheme: 'light', serviceWorkers: 'block' });

test('palette selection reaches a Merchant sibling and respects Licensing identity', async ({ context, appearanceProfile }) => {
  const { merchant, sibling, licensing } = await openTabs(context, appearanceProfile);

  await selectDistinctDarkPalettes(merchant, sibling, licensing);
  await expectAppearance(merchant, 'cobalt', 'Cobalt', 'Dark');
  await expectAppearance(sibling, 'cobalt', 'Cobalt', 'Dark');
  await expectAppearance(licensing, 'lagoon', 'Lagoon', 'Dark');
  expect(await readAppearanceStorage(sibling)).toEqual({ merchant: 'cobalt', licensing: 'lagoon', mode: 'dark' });

  await deliverStorageChange([sibling, licensing], unrelatedKey, () =>
    merchant.evaluate((key) => localStorage.setItem(key, 'graphite'), unrelatedKey),
  );
  await expectAppearance(sibling, 'cobalt', 'Cobalt', 'Dark');
  await expectAppearance(licensing, 'lagoon', 'Lagoon', 'Dark');
  expect(await readAppearanceStorage(sibling)).toEqual({ merchant: 'cobalt', licensing: 'lagoon', mode: 'dark' });
});

test('removing the Merchant palette preserves Licensing and the shared Dark preference', async ({ context, appearanceProfile }) => {
  const { merchant, sibling, licensing } = await openTabs(context, appearanceProfile);
  await selectDistinctDarkPalettes(merchant, sibling, licensing);
  await expectAppearance(sibling, 'cobalt', 'Cobalt', 'Dark');
  await expectAppearance(licensing, 'lagoon', 'Lagoon', 'Dark');

  await deliverStorageChange([sibling, licensing], merchantPaletteKey, () =>
    merchant.evaluate((key) => localStorage.removeItem(key), merchantPaletteKey),
  );
  await expectAppearance(sibling, 'ib-default', 'IB-Default', 'Dark');
  await expectAppearance(licensing, 'lagoon', 'Lagoon', 'Dark');
  expect(await readAppearanceStorage(sibling)).toEqual({ merchant: null, licensing: 'lagoon', mode: 'dark' });
});

test('clearing storage restores both receiving apps to IB-Default and System', async ({ context, appearanceProfile }) => {
  const { merchant, sibling, licensing } = await openTabs(context, appearanceProfile);
  await selectDistinctDarkPalettes(merchant, sibling, licensing);
  await expectAppearance(sibling, 'cobalt', 'Cobalt', 'Dark');
  await expectAppearance(licensing, 'lagoon', 'Lagoon', 'Dark');

  await deliverStorageChange([sibling, licensing], null, () => merchant.evaluate(() => localStorage.clear()));
  for (const receiver of [sibling, licensing]) {
    await expectAppearance(receiver, 'ib-default', 'IB-Default', 'System', 'light');
    await receiver.emulateMedia({ colorScheme: 'dark' });
    await expectAppearance(receiver, 'ib-default', 'IB-Default', 'System', 'dark');
  }
  expect(await readAppearanceStorage(sibling)).toEqual({ merchant: null, licensing: null, mode: null });
});

async function openTabs(context: BrowserContext, profile: AppearanceProfileFixture) {
  const merchant = await profile.openAppPage(context, 'merchant');
  const sibling = await profile.openAppPage(context, 'merchant');
  const licensing = await profile.openAppPage(context, 'licensing');
  for (const tab of [merchant, sibling, licensing]) {
    await expect(appearanceButton(tab)).toBeVisible();
    expect(new URL(tab.url()).origin).toBe(profile.origin);
  }
  return { merchant, sibling, licensing };
}

async function selectDistinctDarkPalettes(merchant: Page, sibling: Page, licensing: Page): Promise<void> {
  await deliverStorageChange([merchant, sibling], licensingPaletteKey, () => selectPalette(licensing, 'Lagoon'));
  await expect(merchant.locator('html')).toHaveAttribute('data-palette', 'ib-default');
  await expect(sibling.locator('html')).toHaveAttribute('data-palette', 'ib-default');

  const dialog = await openAppearance(merchant);
  await modeButton(dialog, 'Dark').click();
  await merchant.keyboard.press('Escape');
  await expect(dialog).toBeHidden();

  await deliverStorageChange([sibling, licensing], merchantPaletteKey, () => selectPalette(merchant, 'Cobalt'));
}

// Observe native delivery before asserting that a receiver ignored a foreign key.
async function deliverStorageChange(
  receivers: readonly Page[],
  key: string | null,
  change: () => Promise<void>,
): Promise<void> {
  const observations = await Promise.all(receivers.map((page) => page.evaluateHandle((expectedKey) => ({
    received: new Promise<void>((resolve) => {
      const onStorage = (event: StorageEvent) => {
        if (event.isTrusted && event.storageArea === localStorage && event.key === expectedKey) {
          window.removeEventListener('storage', onStorage);
          resolve();
        }
      };
      window.addEventListener('storage', onStorage);
    }),
  }), key)));

  try {
    await change();
    await Promise.all(observations.map((observation) => observation.evaluate(({ received }) => received)));
  } finally {
    await Promise.all(observations.map((observation) => observation.dispose()));
  }
}

function appearanceButton(page: Page): Locator {
  return page.getByRole('button', { name: 'Appearance', exact: true });
}

async function openAppearance(page: Page): Promise<Locator> {
  await appearanceButton(page).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  return dialog;
}

function modeButton(dialog: Locator, name: 'Dark' | 'System'): Locator {
  return dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name, exact: true });
}

async function selectPalette(page: Page, name: string): Promise<void> {
  const dialog = await openAppearance(page);
  const swatch = dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name, exact: true });
  await swatch.click();
  await expect(swatch).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(name);
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
}

async function expectAppearance(
  page: Page,
  paletteId: string,
  paletteName: string,
  mode: 'Dark' | 'System',
  resolvedMode: 'dark' | 'light' = 'dark',
): Promise<void> {
  const root = page.locator('html');
  await expect(root).toHaveAttribute('data-palette', paletteId);
  await expect(root).toHaveAttribute('data-theme', resolvedMode);
  const dialog = await openAppearance(page);
  await expect(
    dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: paletteName, exact: true }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(paletteName);
  await expect(modeButton(dialog, mode)).toHaveAttribute('aria-pressed', 'true');
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
}
