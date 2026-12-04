import { expect, type Page } from '@playwright/test';
import { type ApprovedPaletteSpec } from '../fixtures/palette-audit.helper';

const PALETTE_KEY = 'intelibill.merchant.palette.v1';
const MODE_KEY = 'intelibill.theme.v1';

type Mode = 'light' | 'dark';

export async function selectScreenAppearance(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: Mode,
): Promise<void> {
  await page.emulateMedia({ media: 'screen' });
  await page.evaluate(({ palette, mode, paletteKey, modeKey }) => {
    for (const [key, value] of [[paletteKey, palette], [modeKey, mode]]) {
      localStorage.setItem(key, value);
      window.dispatchEvent(new StorageEvent('storage', { key, newValue: value, storageArea: localStorage }));
    }
  }, { palette: spec.id, mode, paletteKey: PALETTE_KEY, modeKey: MODE_KEY });
  await assertScreenAppearance(page, spec, mode);
}

export async function assertScreenAppearance(page: Page, spec: ApprovedPaletteSpec, mode: Mode): Promise<void> {
  const root = page.locator('html');
  await expect(root).toHaveAttribute('data-palette', spec.id);
  await expect(root).toHaveAttribute('data-theme', mode);
  await expect(page.locator('.screen-controls')).toBeVisible();
  const state = await root.evaluate((element) => ({
    palette: localStorage.getItem('intelibill.merchant.palette.v1'),
    mode: localStorage.getItem('intelibill.theme.v1'),
    canvas: getComputedStyle(element).getPropertyValue('--ib-bg').trim().toLowerCase(),
  }));
  expect(state).toEqual({ palette: spec.id, mode, canvas: spec[mode].canvas.toLowerCase() });
}

export async function printAppearance(page: Page): Promise<unknown> {
  return page.locator('.invoice-document').evaluate((paper) => {
    const elements = [paper, ...paper.querySelectorAll('*')];
    return elements.map((element) => {
      const style = getComputedStyle(element);
      const rect = element.getBoundingClientRect();
      return {
        tag: element.tagName,
        text: element.childElementCount ? '' : element.textContent?.trim(),
        color: style.color,
        background: style.backgroundColor,
        border: [style.borderTopColor, style.borderRightColor, style.borderBottomColor, style.borderLeftColor],
        font: [style.fontFamily, style.fontSize, style.fontWeight],
        rect: [rect.x, rect.y, rect.width, rect.height],
      };
    });
  });
}
