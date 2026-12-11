import { requiredValue } from '../../helpers/required-value';
import { expect, type Browser, type Page } from '@playwright/test';

type Mode = 'light' | 'dark';

const MODE_KEY = 'intelibill.theme.v1';
const CANVASES = {
  'ib-default': { light: '#f7f7f5', dark: '#0f1115' },
  'indigo-ink': { light: '#f1f2f7', dark: '#1a1b29' },
  cobalt: { light: '#edf2fc', dark: '#10192b' },
  graphite: { light: '#eaecef', dark: '#121315' },
  lagoon: { light: '#e4f2f1', dark: '#0c2024' },
} as const;

type Palette = keyof typeof CANVASES;

export interface ThemeEntry {
  readonly app: 'merchant' | 'licensing';
  readonly path: string;
  readonly root: string;
  readonly shell: string;
  readonly setup: (page: Page) => Promise<unknown>;
}

interface ThemeCase {
  readonly name: string;
  readonly os: Mode;
  readonly mode?: string;
  readonly palette?: string;
  readonly otherPalette?: Palette;
  readonly expectedMode: Mode;
  readonly expectedPalette: Palette;
  readonly storageFault?: 'palette-read' | 'mode-read' | 'denied' | 'write';
  readonly delayStyles?: boolean;
}

export const savedThemeCases: readonly ThemeCase[] = Object.keys(CANVASES).flatMap((id) => {
  const palette = id as Palette;
  return (['light', 'dark'] as const).map((mode) => ({
    name: `${palette} ${mode}`,
    os: mode === 'light' ? 'dark' : 'light',
    mode,
    palette,
    otherPalette: palette === 'lagoon' ? 'cobalt' : 'lagoon',
    expectedMode: mode,
    expectedPalette: palette,
    delayStyles: palette === 'cobalt' && mode === 'dark',
  }));
});

type ThemeResolution = Omit<ThemeCase, 'expectedMode' | 'expectedPalette'>;

function resolves(input: ThemeResolution, expectedMode: Mode, expectedPalette: Palette = 'ib-default'): ThemeCase {
  return { ...input, expectedMode, expectedPalette };
}

export const fallbackThemeCases: readonly ThemeCase[] = [
  resolves({ name: 'fresh dark OS', os: 'dark' }, 'dark'),
  resolves({ name: 'legacy dark-only profile', os: 'light', mode: 'dark' }, 'dark'),
  resolves({ name: 'unknown palette', os: 'dark', mode: 'light', palette: 'obsolete' }, 'light'),
  resolves({ name: 'prototype name as palette', os: 'light', mode: 'dark', palette: 'constructor' }, 'dark'),
  resolves({ name: 'malformed palette', os: 'light', mode: 'dark', palette: '{"id":"cobalt"}' }, 'dark'),
  resolves({ name: 'invalid mode', os: 'dark', mode: 'Dark', palette: 'graphite' }, 'dark', 'graphite'),
  resolves({
    name: 'palette read denied', os: 'dark', mode: 'light', palette: 'cobalt', storageFault: 'palette-read',
  }, 'light'),
  resolves({
    name: 'mode read denied', os: 'dark', mode: 'light', palette: 'cobalt', storageFault: 'mode-read',
  }, 'dark', 'cobalt'),
];

export const storageDeniedCase = resolves({
  name: 'localStorage denied', os: 'dark', mode: 'light', palette: 'cobalt', storageFault: 'denied',
}, 'dark');

interface AppearanceFrame {
  readonly palette: string | undefined;
  readonly mode: string | undefined;
  readonly dark: boolean;
  readonly colorScheme: string;
  readonly htmlCanvas: string;
  readonly bodyCanvas: string;
  readonly themeColors: readonly { content: string; media: string | null }[];
}

interface AppearanceTrace {
  readonly frames: AppearanceFrame[];
  readonly signInVisible: boolean;
}

declare global {
  interface Window {
    readonly appearanceTrace: AppearanceTrace;
    readonly appearanceWrites: [string, string][];
  }
}

const USERNAME = 'form input[autocomplete="username"]';

async function probeStorage(page: Page, entry: ThemeEntry, scenario: ThemeCase): Promise<void> {
  await page.addInitScript(({ paletteKey, modeKey, storageFault }) => {
    const writes: [string, string][] = [];
    Object.defineProperty(window, 'appearanceWrites', { value: writes });

    if (storageFault === 'denied') {
      Object.defineProperty(window, 'localStorage', {
        get() { throw new DOMException('Storage denied', 'SecurityError'); },
      });
    }

    const originalGet = Storage.prototype.getItem;
    Storage.prototype.getItem = function (key: string): string | null {
      if ((storageFault === 'palette-read' && key === paletteKey) || (storageFault === 'mode-read' && key === modeKey)) {
        throw new DOMException('Storage read denied', 'SecurityError');
      }
      return originalGet.call(this, key);
    };

    const originalSet = Storage.prototype.setItem;
    Storage.prototype.setItem = function (key: string, value: string): void {
      if (key === modeKey || /^intelibill\.(merchant|licensing)\.palette\.v1$/.test(key)) {
        writes.push([key, value]);
        if (storageFault === 'write') {
          throw new DOMException('Storage full', 'QuotaExceededError');
        }
      }
      originalSet.call(this, key, value);
    };
  }, { paletteKey: paletteKeyFor(entry.app), modeKey: MODE_KEY, storageFault: scenario.storageFault });
}

async function installFrameSampler(page: Page, entry: ThemeEntry): Promise<void> {
  await page.addInitScript(({ rootSelector, fieldSelector }) => {
    const frames: AppearanceFrame[] = [];
    let signInVisible = false;
    Object.defineProperty(window, 'appearanceTrace', {
      value: { frames, get signInVisible() { return signInVisible; } },
    });

    function sample(): void {
      if (!document.querySelector(rootSelector)) {
        requestAnimationFrame(sample);
        return;
      }
      const html = document.documentElement;
      const rootStyle = getComputedStyle(html);
      frames.push({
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
      });
      const field = document.querySelector(fieldSelector);
      signInVisible = !!field?.getClientRects().length && getComputedStyle(field).visibility === 'visible';
      if (!signInVisible) {
        requestAnimationFrame(sample);
      }
    }

    requestAnimationFrame(sample);
  }, {
    rootSelector: entry.root,
    fieldSelector: `${entry.shell} ${USERNAME}`,
  });
}

function paletteKeyFor(app: ThemeEntry['app']): string {
  return `intelibill.${app}.palette.v1`;
}

function seedPreferences(entry: ThemeEntry, scenario: ThemeCase): { name: string; value: string }[] {
  const otherApp = entry.app === 'merchant' ? 'licensing' : 'merchant';
  const preferences = new Map([
    [MODE_KEY, scenario.mode],
    [paletteKeyFor(entry.app), scenario.palette],
    [paletteKeyFor(otherApp), scenario.otherPalette],
  ]);
  return Array.from(preferences).flatMap(([name, value]) => value === undefined ? [] : [{ name, value }]);
}

function expectedFrame(mode: Mode, palette: Palette): AppearanceFrame {
  const hex = CANVASES[palette][mode];
  const channels = requiredValue(hex.slice(1).match(/../g)).map((channel) => Number.parseInt(channel, 16));
  const canvas = `rgb(${channels.join(', ')})`;
  return {
    mode,
    palette,
    dark: mode === 'dark',
    colorScheme: mode,
    htmlCanvas: canvas,
    bodyCanvas: canvas,
    themeColors: [{ content: hex, media: null }],
  };
}

async function observeBeforeAngular(page: Page, url: string, entry: ThemeEntry, scenario: ThemeCase): Promise<void> {
  const main = Promise.withResolvers<void>();
  const styles = Promise.withResolvers<void>();
  const mainPattern = /\/main-[^/]+\.js$/;
  const stylesPattern = /\/styles-[^/]+\.css$/;
  await page.route(mainPattern, async (route) => {
    await main.promise;
    await route.continue();
  });
  if (scenario.delayStyles) {
    await page.route(stylesPattern, async (route) => {
      await styles.promise;
      await route.continue();
    });
  }

  try {
    const heldRequests = [page.waitForRequest(mainPattern)];
    if (scenario.delayStyles) {
      heldRequests.push(page.waitForRequest(stylesPattern));
    }
    await Promise.all([page.goto(url, { waitUntil: 'commit' }), ...heldRequests]);
    await page.waitForFunction(() => window.appearanceTrace?.frames.length > 0);
    await expect(page.locator(entry.root)).toBeEmpty();
    const [firstFrame] = await page.evaluate(() => window.appearanceTrace.frames);
    expect(firstFrame).toEqual(expectedFrame(scenario.expectedMode, scenario.expectedPalette));
  } finally {
    styles.resolve();
    main.resolve();
  }
}

async function assertSignInAppearance(page: Page, entry: ThemeEntry, mode: Mode, palette: Palette): Promise<void> {
  const frame = expectedFrame(mode, palette);
  const shell = page.locator(entry.shell);
  const field = shell.locator(USERNAME);
  await expect(field).toBeVisible();
  await expect(field).toHaveCSS('color-scheme', mode);
  await expect(shell).toHaveCSS('background-color', frame.bodyCanvas);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('html')).toHaveAttribute('data-palette', palette);
  await expect(page.locator('html')).toHaveCSS('background-color', frame.htmlCanvas);
  expect(await page.locator('html').evaluate((root) => root.classList.contains('dark'))).toBe(frame.dark);
  await expect(page.locator('meta[name="theme-color"]')).toHaveAttribute('content', requiredValue(frame.themeColors[0]).content);
}

export async function exerciseFirstPaint(
  browser: Browser,
  origin: string,
  entry: ThemeEntry,
  scenario: ThemeCase,
  afterSignIn?: (page: Page) => Promise<void>,
): Promise<void> {
  const context = await browser.newContext({
    locale: 'en-IN',
    colorScheme: scenario.os,
    serviceWorkers: 'block',
    storageState: {
      cookies: [],
      origins: [{ origin, localStorage: seedPreferences(entry, scenario) }],
    },
  });
  try {
    const page = await context.newPage();
    const pageErrors: string[] = [];
    page.on('pageerror', (error) => pageErrors.push(error.message));
    await entry.setup(page);
    await probeStorage(page, entry, scenario);
    await installFrameSampler(page, entry);
    await observeBeforeAngular(page, origin + entry.path, entry, scenario);
    await assertSignInAppearance(page, entry, scenario.expectedMode, scenario.expectedPalette);
    await page.waitForFunction(() => window.appearanceTrace.signInVisible);
    const { frames, writes } = await page.evaluate(() => ({
      frames: window.appearanceTrace.frames,
      writes: window.appearanceWrites,
    }));
    expect(writes).toEqual([]);
    const expected = expectedFrame(scenario.expectedMode, scenario.expectedPalette);
    expect(frames).toEqual(frames.map(() => expected));
    await afterSignIn?.(page);
    expect(pageErrors).toEqual([]);
  } finally {
    await context.close();
  }
}

export async function exerciseFailedThemeWrites(browser: Browser, origin: string, entry: ThemeEntry): Promise<void> {
  const scenario = resolves({
    name: 'write failure', os: 'dark', mode: 'light', palette: 'cobalt', storageFault: 'write',
  }, 'light', 'cobalt');
  await exerciseFirstPaint(browser, origin, entry, scenario, async (page) => {
    const trigger = page.locator(entry.shell).getByRole('button', { name: 'Appearance' });
    const picker = page.getByRole('dialog', { name: 'Appearance' });

    await trigger.click();
    const paletteGroup = picker.getByRole('group', { name: 'Palette' });
    await expect(paletteGroup.getByRole('button', { name: 'Cobalt', exact: true })).toHaveAttribute('aria-pressed', 'true');
    const lagoonSwatch = paletteGroup.getByRole('button', { name: 'Lagoon', exact: true });
    await lagoonSwatch.click();
    await expect(lagoonSwatch).toHaveAttribute('aria-pressed', 'true');
    await expect(picker.locator('.ib-theme-field__value')).toHaveText('Lagoon');
    await assertSignInAppearance(page, entry, 'light', 'lagoon');

    await page.keyboard.press('Escape');
    await expect(trigger).toBeFocused();
    await trigger.click();
    await expect(picker.locator('.ib-theme-field__value')).toHaveText('Lagoon');
    await expect(paletteGroup.getByRole('button', { name: 'Lagoon', exact: true })).toHaveAttribute('aria-pressed', 'true');
    const darkMode = picker.getByRole('group', { name: 'Theme' }).getByRole('button', { name: 'Dark' });
    await darkMode.click();
    await expect(darkMode).toHaveAttribute('aria-pressed', 'true');
    await assertSignInAppearance(page, entry, 'dark', 'lagoon');

    const paletteKey = paletteKeyFor(entry.app);
    expect(await page.evaluate(() => window.appearanceWrites)).toEqual([[paletteKey, 'lagoon'], [MODE_KEY, 'dark']]);

    await page.reload();
    await assertSignInAppearance(page, entry, 'light', 'cobalt');
    expect(await page.evaluate((keys) => keys.map((key) => localStorage.getItem(key)), [paletteKey, MODE_KEY]))
      .toEqual(['cobalt', 'light']);
  });
}
