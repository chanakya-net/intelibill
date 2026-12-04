import { expect, type Page } from '@playwright/test';
import {
  expectContrastAtLeast,
  hexToCssRgb,
  PALETTE_MODE_MATRIX,
  type ApprovedPaletteSpec,
} from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';

export { PALETTE_MODE_MATRIX };

export async function seedPalette(page: Page, palette: string, mode: string): Promise<void> {
  await page.addInitScript(({ palette, mode }) => {
    localStorage.setItem('intelibill.licensing.palette.v1', palette);
    localStorage.setItem('intelibill.theme.v1', mode);
  }, { palette, mode });
}

export async function assertConsolePalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const colors = spec[mode];
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('.adm-shell')).toHaveCSS('background-color', hexToCssRgb(colors.canvas));
  await expect(page.locator('.adm-shell')).toHaveCSS('color', hexToCssRgb(colors.ink));
  await expect(page.locator('.ib-panel').first()).toHaveCSS('background-color', hexToCssRgb(colors.surface));
  await expectContrastAtLeast(page.locator('h1'), 4.5, `${spec.id} ${mode} heading`);
}
