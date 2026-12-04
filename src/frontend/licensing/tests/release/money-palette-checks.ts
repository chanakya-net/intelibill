import { expect, type Locator, type Page } from '@playwright/test';
import {
  compositeOver, contrastRatio, expectContrastAtLeast, parseRgbaChannels, readRootTokenRgb, sampleElementColors,
} from '../../../intelibill/tests/ui-audit/fixtures/palette-audit.helper';

async function settleTransitions(locator: Locator): Promise<void> {
  await locator.evaluate(async element => {
    await new Promise<void>(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve())));
    await Promise.all(element.getAnimations().map(animation => animation.finished));
  });
}

export async function assertMoneyFocus(page: Page): Promise<void> {
  const currency = page.getByTestId('money-currency');
  await page.getByTestId('money-to').focus();
  for (let step = 0; step < 8 && !(await currency.evaluate(element => element === document.activeElement)); step++) {
    await page.keyboard.press('Tab');
  }
  await expect(currency).toBeFocused();
  await currency.evaluate(async element => {
    await Promise.all(element.getAnimations().map(animation => animation.finished));
  });
  const shadow = await currency.evaluate(element => getComputedStyle(element).boxShadow);
  const ring = await readRootTokenRgb(page, '--ib-ring');
  expect(parseRgbaChannels(ring)[3], 'focus ring opacity').toBeGreaterThan(0);
  expect(shadow).toContain(ring);
  expect(shadow).toContain('3px');
  await currency.selectOption('INR');
  await expect(currency).toHaveValue('INR');
}

export async function assertSelectChevron(page: Page): Promise<void> {
  const currency = page.getByTestId('money-currency');
  const sample = await sampleElementColors(currency);
  const ink = await readRootTokenRgb(page, '--ib-ink-2');
  expect(sample.backgroundImage).toContain(ink);
  const foreground = compositeOver(parseRgbaChannels(ink), sample.effectiveBackground);
  expect(contrastRatio(foreground, sample.effectiveBackground), 'select chevron contrast').toBeGreaterThanOrEqual(3);
}

export async function assertSelectForcedColors(page: Page): Promise<void> {
  const currency = page.getByTestId('money-currency');
  await page.emulateMedia({ forcedColors: 'active' });
  try {
    const style = await currency.evaluate(element => {
      const computed = getComputedStyle(element);
      return { appearance: computed.appearance, backgroundImage: computed.backgroundImage };
    });
    const hasNativeIndicator = style.appearance !== 'none';
    const hasUrlIndicator = style.backgroundImage.includes('url(');
    expect(hasNativeIndicator || hasUrlIndicator, `forced-colors select indicator: ${JSON.stringify(style)}`).toBe(true);
  } finally {
    await page.emulateMedia({ forcedColors: 'none' });
  }
}

export async function assertRefundSelection(page: Page): Promise<void> {
  const selected = page.getByTestId('money-view-Refund');
  const idle = page.getByTestId('money-view-Receipt');
  await selected.click();
  await expect(selected).toHaveAttribute('aria-pressed', 'true');
  await page.mouse.move(0, 0);
  await selected.evaluate(element => (element as HTMLElement).blur());
  await Promise.all([settleTransitions(selected), settleTransitions(idle)]);
  expect(await selected.evaluate(element => element.matches(':hover') || element.matches(':focus'))).toBe(false);
  expect(await idle.evaluate(element => element.matches(':hover') || element.matches(':focus'))).toBe(false);
  await expectContrastAtLeast(selected, 4.5, 'selected refund filter');
  const readStyle = (locator: Locator) => locator.evaluate(element => {
    const computed = getComputedStyle(element);
    return { bg: computed.backgroundColor, color: computed.color, border: computed.borderTopColor };
  });
  expect(await readStyle(selected), 'settled selected vs idle filter').not.toEqual(await readStyle(idle));
  await expect(page.getByTestId('money-row')).toHaveCount(1);
  await expect(page.getByTestId('money-row')).toHaveAttribute('data-kind', 'Refund');
  await expect(page.getByTestId('money-row')).toContainText('Outcome unknown');
}

export async function switchReportPalette(page: Page): Promise<void> {
  await page.locator('.adm-topbar').getByRole('button', { name: 'Appearance' }).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await dialog.getByRole('combobox', { name: /Palette/ }).click();
  const listbox = page.getByRole('listbox', { name: /Palette/ });
  await listbox.getByRole('option', { name: 'Cobalt', exact: true }).click();
  await expect(listbox).toHaveCount(0);
  await dialog.getByRole('combobox', { name: 'Palette: Cobalt' }).focus();
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(page.locator('html')).toHaveAttribute('data-palette', 'cobalt');
}
