import { expect, type Page } from '@playwright/test';

export const COBALT_DARK_CANVAS = 'rgb(16, 25, 43)';
export const COBALT_DARK_INK = 'rgb(236, 241, 255)';

interface AppearanceSample {
  readonly palette: string | undefined;
  readonly mode: string | undefined;
  readonly dark: boolean;
  readonly colorScheme: string;
  readonly htmlCanvas: string;
  readonly bodyCanvas: string;
  readonly themeColors: readonly { readonly content: string; readonly media: string | null }[];
}

interface InteractiveAppearanceSample extends AppearanceSample {
  readonly rootEmpty: boolean;
}

interface OfflineAppearanceTrace {
  interactive: InteractiveAppearanceSample | null;
  readonly frames: AppearanceSample[];
  checkoutVisible: boolean;
}

const COBALT_DARK_SAMPLE: AppearanceSample = {
  palette: 'cobalt',
  mode: 'dark',
  dark: true,
  colorScheme: 'dark',
  htmlCanvas: COBALT_DARK_CANVAS,
  bodyCanvas: COBALT_DARK_CANVAS,
  themeColors: [{ content: '#10192b', media: null }],
};

export async function selectCobaltDarkAppearance(page: Page): Promise<void> {
  await page.locator('.shell-utility-controls').getByRole('button', { name: 'Appearance' }).click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();

  const darkMode = dialog.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' });
  await darkMode.click();
  await expect(darkMode).toHaveAttribute('aria-pressed', 'true');

  const cobaltSwatch = dialog.getByRole('group', { name: 'Palette' }).getByRole('button', { name: 'Cobalt', exact: true });
  await cobaltSwatch.click();
  await expect(cobaltSwatch).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText('Cobalt');

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);

  const stored = await page.evaluate(() => ({
    theme: localStorage.getItem('intelibill.theme.v1'),
    palette: localStorage.getItem('intelibill.merchant.palette.v1'),
  }));
  expect(stored).toEqual({ theme: 'dark', palette: 'cobalt' });
}

export async function installOfflineAppearanceObserver(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const trace: OfflineAppearanceTrace = { interactive: null, frames: [], checkoutVisible: false };
    Object.defineProperty(window, '__offlineAppearanceTrace', { value: trace });

    function readSample(): AppearanceSample {
      const html = document.documentElement;
      const rootStyle = getComputedStyle(html);
      return {
        palette: html.dataset['palette'],
        mode: html.dataset['theme'],
        dark: html.classList.contains('dark'),
        colorScheme: rootStyle.colorScheme,
        htmlCanvas: rootStyle.backgroundColor,
        bodyCanvas: getComputedStyle(document.body).backgroundColor,
        themeColors: Array.from(document.querySelectorAll<HTMLMetaElement>('meta[name="theme-color"]'), (meta) => ({
          content: meta.content.toLowerCase(),
          media: meta.getAttribute('media'),
        })),
      };
    }

    document.addEventListener('readystatechange', () => {
      if (document.readyState !== 'interactive' || trace.interactive !== null || !document.body) {
        return;
      }
      const root = document.querySelector('app-root');
      trace.interactive = {
        ...readSample(),
        rootEmpty: root !== null && root.childElementCount === 0,
      };
    });

    function sampleFrame(): void {
      if (!document.body) {
        requestAnimationFrame(sampleFrame);
        return;
      }
      trace.frames.push(readSample());
      const summary = document.querySelector('app-cart-checkout-summary .summary-total');
      trace.checkoutVisible =
        summary !== null && summary.getClientRects().length > 0 && getComputedStyle(summary).visibility === 'visible';
      if (!trace.checkoutVisible) {
        requestAnimationFrame(sampleFrame);
      }
    }

    requestAnimationFrame(sampleFrame);
  });
}

export async function assertOfflineAppearanceTrace(page: Page): Promise<void> {
  await page.waitForFunction(
    () => (window as unknown as { __offlineAppearanceTrace?: OfflineAppearanceTrace }).__offlineAppearanceTrace?.checkoutVisible === true,
    undefined,
    { timeout: 30_000 },
  );
  const trace = await page.evaluate(
    () => (window as unknown as { __offlineAppearanceTrace: OfflineAppearanceTrace }).__offlineAppearanceTrace,
  );
  expect(trace.interactive).not.toBeNull();
  expect(trace.interactive).toEqual({ ...COBALT_DARK_SAMPLE, rootEmpty: true });
  expect(trace.frames.length).toBeGreaterThan(0);
  expect(trace.frames).toEqual(trace.frames.map(() => COBALT_DARK_SAMPLE));
}
