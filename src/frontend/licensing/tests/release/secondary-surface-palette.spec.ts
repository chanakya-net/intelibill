import { resolve } from 'node:path';
import { expect, test } from '@playwright/test';
import { expectContrastAtLeast } from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';
import { seedPalette } from './palette-matrix.fixture';
import {
  installEmptyFinanceFixture,
  installSecondaryFixtures,
  secondaryFixtureAccount,
  secondaryFixtureOrder,
} from './secondary-surface-fixture';
import { startStaticServer } from './static-server';

for (const width of [1440, 390]) {
  test(`Lagoon secondary surfaces remain readable at ${width}px`, async ({ page }) => {
    const server = await startStaticServer(resolve('dist/ADMIN/browser'));
    try {
      await page.setViewportSize({ width, height: 900 });
      await seedPalette(page, 'lagoon', 'light');
      await installSecondaryFixtures(page);
      await page.goto(server.origin + '/');
      await expect(page.getByRole('heading', { name: 'Provider Console' })).toBeVisible();
      if (width < 960) await page.locator('.adm-menu-toggle').click();
      await expectContrastAtLeast(page.locator('.adm-sidebar__footer:visible'), 4.5, 'session footer');
      if (width < 960) await page.keyboard.press('Escape');
      const card = page.locator('.adm-action-card').first();
      await card.hover();
      await card.evaluate(async element => {
        await Promise.all(element.getAnimations().map(a => a.finished));
      });
      await expectContrastAtLeast(card.locator('.adm-action-card__desc'), 4.5, 'hovered card description');
      for (const path of ['/attention/finance', '/attention/access']) {
        await page.goto(server.origin + path);
        await expect(page.locator('.attention-count-card dt').first()).toBeVisible();
        await expectContrastAtLeast(page.locator('.attention-count-card dt').first(), 4.5, `${path} count`);
      }
      await expect(page.getByTestId('access-permit-disclaimer')).toBeVisible();
      await expectContrastAtLeast(page.getByTestId('access-permit-disclaimer'), 4.5, 'access permit disclaimer');
      await page.goto(`${server.origin}/payments?account=${secondaryFixtureAccount}&order=${secondaryFixtureOrder}`);
      await page.getByTestId('admin-confirmation-list').click();
      const confirmationMeta = page.locator('.confirmation-row small').first();
      await expect(confirmationMeta).toContainText('Manual');
      await expect(confirmationMeta).toContainText('RCT-2345-6789');
      await expect(confirmationMeta).toContainText('500.00');
      await expectContrastAtLeast(confirmationMeta, 4.5, 'payment confirmation metadata');
      await installEmptyFinanceFixture(page);
      await page.goto(server.origin + '/attention/finance');
      await expect(page.getByTestId('attention-empty')).toBeVisible();
      await expectContrastAtLeast(page.getByTestId('attention-empty'), 4.5, 'empty finance queue');
      await page.goto(server.origin + '/audit');
      await expect(page.locator('.event-time')).toBeVisible();
      await expectContrastAtLeast(page.locator('.event-time'), 4.5, 'audit timestamp');
      await page.goto(server.origin + '/catalogue');
      await expect(page.locator('.plan__meta')).toBeVisible();
      await expectContrastAtLeast(page.locator('.plan__meta'), 4.5, 'plan price');
      await page.goto(server.origin + '/auth/mfa-enrollment');
      await expect(page.locator('.adm-qr-meta__account')).toContainText('fixture@example.com');
      await expectContrastAtLeast(page.locator('.adm-qr-meta__account'), 4.5, 'authenticator account');
    } finally {
      await server.close();
    }
  });
}
