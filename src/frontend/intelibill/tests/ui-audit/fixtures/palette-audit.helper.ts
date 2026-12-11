import AxeBuilder from '@axe-core/playwright';
import { expect, type Locator, type Page } from '@playwright/test';

export interface PaletteModeColors {
  readonly canvas: string;
  readonly surface: string;
  readonly rail: string;
  readonly ink: string;
  readonly primary: string;
  readonly primaryFg: string;
}

export interface ApprovedPaletteSpec {
  readonly id: 'ib-default' | 'indigo-ink' | 'cobalt' | 'graphite' | 'lagoon';
  readonly name: string;
  readonly light: PaletteModeColors;
  readonly dark: PaletteModeColors;
}

export const APPROVED_PALETTES: readonly ApprovedPaletteSpec[] = [
  {
    id: 'indigo-ink',
    name: 'Indigo Ink',
    light: { canvas: '#F1F2F7', surface: '#FFFFFF', rail: '#E9EBF3', ink: '#27283B', primary: '#504C8C', primaryFg: '#FFFFFF' },
    dark: { canvas: '#1A1B29', surface: '#242638', rail: '#1C1E30', ink: '#F1F0F9', primary: '#B7B1ED', primaryFg: '#1A1B29' },
  },
  {
    id: 'cobalt',
    name: 'Cobalt',
    light: { canvas: '#EDF2FC', surface: '#FFFFFF', rail: '#F5F8FF', ink: '#162748', primary: '#2452B5', primaryFg: '#FFFFFF' },
    dark: { canvas: '#10192B', surface: '#182239', rail: '#131E33', ink: '#ECF1FF', primary: '#93B4FF', primaryFg: '#10192B' },
  },
  {
    id: 'graphite',
    name: 'Graphite',
    light: { canvas: '#EAECEF', surface: '#FFFFFF', rail: '#F3F4F5', ink: '#1C2026', primary: '#353A43', primaryFg: '#FFFFFF' },
    dark: { canvas: '#121315', surface: '#212326', rail: '#18191C', ink: '#F5F5F3', primary: '#E2E3E5', primaryFg: '#121315' },
  },
  {
    id: 'lagoon',
    name: 'Lagoon',
    light: { canvas: '#E4F2F1', surface: '#F9FEFD', rail: '#EDF8F7', ink: '#12373C', primary: '#006A75', primaryFg: '#FFFFFF' },
    dark: { canvas: '#0C2024', surface: '#142D33', rail: '#10272B', ink: '#E4F5F6', primary: '#6AD0D5', primaryFg: '#0C2024' },
  },
  {
    id: 'ib-default',
    name: 'IB-Default',
    light: { canvas: '#F7F7F5', surface: '#FFFFFF', rail: '#FFFFFF', ink: '#18181B', primary: '#C2410C', primaryFg: '#FFFFFF' },
    dark: { canvas: '#0F1115', surface: '#16191F', rail: '#12151A', ink: '#F3F4F6', primary: '#E57A54', primaryFg: '#180E0A' },
  },
];

export const PALETTE_MODE_MATRIX = APPROVED_PALETTES.flatMap((spec) =>
  (['light', 'dark'] as const).map((mode) => ({ spec, mode })),
);

export function alternatePaletteFor(id: ApprovedPaletteSpec['id']): ApprovedPaletteSpec {
  return id === 'cobalt' ? APPROVED_PALETTES[3] : APPROVED_PALETTES[1];
}

export const STATUS_HEX = {
  light: { success: '#047857', warn: '#B45309', danger: '#BE123C', info: '#1D4ED8' },
  dark: { success: '#10B981', warn: '#F59E0B', danger: '#F43F5E', info: '#60A5FA' },
} as const;

const LEGACY_DEFAULT_DERIVED = {
  light: {
    surface2: '#F0EFEA',
    surface3: '#E7E5DE',
    border: '#E4E2DC',
    borderStrong: '#CDC9BF',
    muted: '#5C5C66',
    primarySoft: '#FFF1E8',
    primaryBorder: '#F3BFA3',
  },
  dark: {
    surface2: '#1E232B',
    surface3: '#262C36',
    border: '#262C36',
    borderStrong: '#37404F',
    muted: '#9CA3AF',
    primarySoft: 'rgba(229, 122, 84, 0.14)',
    primaryBorder: 'rgba(229, 122, 84, 0.36)',
  },
} as const;

export function hexToRgb(hex: string): [number, number, number] {
  const clean = hex.replace('#', '');
  return [
    Number.parseInt(clean.slice(0, 2), 16),
    Number.parseInt(clean.slice(2, 4), 16),
    Number.parseInt(clean.slice(4, 6), 16),
  ];
}

export function hexToCssRgb(hex: string): string {
  const [r, g, b] = hexToRgb(hex);
  return `rgb(${r}, ${g}, ${b})`;
}

export function mixSrgb(foregroundHex: string, ratio: number, backgroundHex: string): [number, number, number] {
  const fg = hexToRgb(foregroundHex);
  const bg = hexToRgb(backgroundHex);
  return [
    Math.round(fg[0] * ratio + bg[0] * (1 - ratio)),
    Math.round(fg[1] * ratio + bg[1] * (1 - ratio)),
    Math.round(fg[2] * ratio + bg[2] * (1 - ratio)),
  ];
}

export type RgbTuple = [number, number, number];
export type RgbaTuple = [number, number, number, number];

export function parseRgbaChannels(cssColor: string): RgbaTuple {
  const srgb = cssColor.match(
    /color\(srgb\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)(?:\s*\/\s*([\d.]+))?\)/,
  );
  if (srgb) {
    return [
      Math.round(Number(srgb[1]) * 255),
      Math.round(Number(srgb[2]) * 255),
      Math.round(Number(srgb[3]) * 255),
      srgb[4] === undefined ? 1 : Number(srgb[4]),
    ];
  }
  const match = cssColor.match(
    /rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)(?:\s*[,/]\s*([\d.]+))?\s*\)/,
  );
  if (!match) {
    throw new Error(`Unexpected CSS color format: ${cssColor}`);
  }
  return [
    Math.round(Number(match[1])),
    Math.round(Number(match[2])),
    Math.round(Number(match[3])),
    match[4] === undefined ? 1 : Number(match[4]),
  ];
}

function parseRgbChannels(cssColor: string): RgbTuple {
  const [r, g, b] = parseRgbaChannels(cssColor);
  return [r, g, b];
}

export function compositeOver(fg: RgbaTuple, bg: RgbTuple): RgbTuple {
  const alpha = Math.max(0, Math.min(1, fg[3]));
  return [
    Math.round(fg[0] * alpha + bg[0] * (1 - alpha)),
    Math.round(fg[1] * alpha + bg[1] * (1 - alpha)),
    Math.round(fg[2] * alpha + bg[2] * (1 - alpha)),
  ];
}

export function relativeLuminance([r, g, b]: RgbTuple): number {
  const linear = [r, g, b].map((channel) => {
    const s = channel / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2];
}

export function contrastRatio(foreground: RgbTuple, background: RgbTuple): number {
  const l1 = relativeLuminance(foreground);
  const l2 = relativeLuminance(background);
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}

export function expectCloseRgb(
  actualCss: string,
  expected: RgbTuple,
  label: string,
  tolerance = 2,
): void {
  const actual = parseRgbChannels(actualCss);
  for (let i = 0; i < 3; i += 1) {
    expect(
      Math.abs(actual[i] - expected[i]),
      `${label} channel ${i}: actual ${actualCss} vs ${expected.join(',')}`,
    ).toBeLessThanOrEqual(tolerance);
  }
}

export interface ElementColorSample {
  readonly color: string;
  readonly background: string;
  readonly effectiveBackground: RgbTuple;
  readonly effectiveForeground: RgbTuple;
  readonly borderColor: string;
  readonly outlineColor: string;
  readonly outlineWidth: string;
  readonly accentColor: string;
  readonly backgroundImage: string;
}

export async function sampleElementColors(locator: Locator): Promise<ElementColorSample> {
  const raw = await locator.evaluate((element) => {
    const style = getComputedStyle(element);
    const chain: string[] = [];
    let cursor: Element | null = element;
    while (cursor) {
      chain.push(getComputedStyle(cursor).backgroundColor);
      cursor = cursor.parentElement;
    }
    return {
      color: style.color,
      background: style.backgroundColor,
      borderColor: style.borderTopColor,
      outlineColor: style.outlineColor,
      outlineWidth: style.outlineWidth,
      accentColor: style.accentColor,
      backgroundImage: style.backgroundImage,
      chain,
    };
  });

  let effectiveBg: RgbTuple = [255, 255, 255];
  for (let index = raw.chain.length - 1; index >= 0; index -= 1) {
    const layer = parseRgbaChannels(raw.chain[index]);
    if (layer[3] > 0) {
      effectiveBg = compositeOver(layer, effectiveBg);
    }
  }
  const effectiveFg = compositeOver(parseRgbaChannels(raw.color), effectiveBg);
  return {
    color: raw.color,
    background: raw.background,
    effectiveBackground: effectiveBg,
    effectiveForeground: effectiveFg,
    borderColor: raw.borderColor,
    outlineColor: raw.outlineColor,
    outlineWidth: raw.outlineWidth,
    accentColor: raw.accentColor,
    backgroundImage: raw.backgroundImage,
  };
}

export async function expectContrastAtLeast(
  locator: Locator,
  minRatio: number,
  label: string,
): Promise<number> {
  const sample = await sampleElementColors(locator);
  const ratio = contrastRatio(sample.effectiveForeground, sample.effectiveBackground);
  expect(
    ratio,
    `${label}: contrast ${ratio.toFixed(2)} < ${minRatio} (fg=${sample.color} over ${sample.effectiveBackground.join(',')})`,
  ).toBeGreaterThanOrEqual(minRatio);
  return ratio;
}

export async function expectAxeColorContrastClean(
  page: Page,
  includeSelector: string,
): Promise<void> {
  const results = await new AxeBuilder({ page })
    .include(includeSelector)
    .withRules(['color-contrast'])
    .analyze();
  const details = results.violations.map((violation) =>
    violation.nodes.map((node) => ({ target: node.target, summary: node.failureSummary })),
  );
  expect(
    results.violations,
    `axe color-contrast violations in ${includeSelector}: ${JSON.stringify(details)}`,
  ).toEqual([]);
}

export async function switchPaletteViaSiblingTab(
  page: Page,
  paletteId: ApprovedPaletteSpec['id'] | null,
): Promise<void> {
  const sibling = await page.context().newPage();
  try {
    await sibling.route('http://127.0.0.1:4300/__palette-sync-helper', (route) =>
      route.fulfill({ status: 200, contentType: 'text/html', body: '<!doctype html><html><body></body></html>' }),
    );
    await sibling.goto('/__palette-sync-helper');
    await sibling.evaluate((nextId) => {
      if (nextId === null) localStorage.removeItem('intelibill.merchant.palette.v1');
      else localStorage.setItem('intelibill.merchant.palette.v1', nextId);
    }, paletteId);
  } finally {
    await sibling.close();
  }
  await expect(page.locator('html')).toHaveAttribute('data-palette', paletteId ?? 'ib-default');
}

export async function readRootTokenRgb(page: Page, tokenName: string): Promise<string> {
  return page.evaluate((prop) => {
    const probe = document.createElement('span');
    probe.style.color = `var(${prop})`;
    document.body.append(probe);
    const value = getComputedStyle(probe).color;
    probe.remove();
    return value;
  }, tokenName);
}

async function readRenderedPaletteSnapshot(page: Page) {
  return page.evaluate(() => {
    const readColor = (prop: string) => {
      const probe = document.createElement('span');
      probe.style.color = `var(${prop})`;
      document.body.append(probe);
      const value = getComputedStyle(probe).color;
      probe.remove();
      return value;
    };
    const element = (selector: string) => {
      const match = document.querySelector(selector);
      if (!match) throw new Error('Missing palette element ' + selector);
      return match;
    };
    const shell = getComputedStyle(element('.app-shell'));
    const sidebar = getComputedStyle(element('.shell-sidebar'));
    const popover = getComputedStyle(element('.ib-theme-popover'));
    const primaryBtn = getComputedStyle(element('.shell-new-sale-btn'));
    const activeLink = element('.shell-sidebar a.ib-nav-link.is-active');
    return {
      canvas: shell.backgroundColor,
      ink: shell.color,
      rail: sidebar.backgroundColor,
      surface: popover.backgroundColor,
      primaryBg: primaryBtn.backgroundColor,
      primaryFg: primaryBtn.color,
      activeStripe: getComputedStyle(activeLink, '::before').backgroundColor,
      surface2: readColor('--ib-surface-2'),
      surface3: readColor('--ib-surface-3'),
      border: readColor('--ib-border'),
      borderStrong: readColor('--ib-border-strong'),
      muted: readColor('--ib-muted'),
      primarySoft: readColor('--ib-primary-soft'),
      primaryBorder: readColor('--ib-primary-border'),
      primaryHover: readColor('--ib-primary-hover'),
      primaryActive: readColor('--ib-primary-active'),
      success: readColor('--ib-success'),
      warn: readColor('--ib-warn'),
      danger: readColor('--ib-danger'),
      info: readColor('--ib-info'),
    };
  });
}

export async function assertRenderedPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const colors = spec[mode];
  const status = STATUS_HEX[mode];

  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);

  const snapshot = await readRenderedPaletteSnapshot(page);

  expect(snapshot.canvas).toBe(hexToCssRgb(colors.canvas));
  expect(snapshot.ink).toBe(hexToCssRgb(colors.ink));
  expect(snapshot.rail).toBe(hexToCssRgb(colors.rail));
  expect(snapshot.surface).toBe(hexToCssRgb(colors.surface));
  expect(snapshot.primaryBg).toBe(hexToCssRgb(colors.primary));
  expect(snapshot.primaryFg).toBe(hexToCssRgb(colors.primaryFg));
  expect(snapshot.activeStripe).toBe(hexToCssRgb(colors.primary));
  expect(snapshot.success).toBe(hexToCssRgb(status.success));
  expect(snapshot.warn).toBe(hexToCssRgb(status.warn));
  expect(snapshot.danger).toBe(hexToCssRgb(status.danger));
  expect(snapshot.info).toBe(hexToCssRgb(status.info));
  expect(snapshot.primaryHover).not.toBe(snapshot.primaryBg);
  expect(snapshot.primaryActive).not.toBe(snapshot.primaryBg);
  expect(snapshot.primaryActive).not.toBe(snapshot.primaryHover);

  assertDerivedRoles(snapshot, spec, mode);
}

function assertDerivedRoles(
  snapshot: Awaited<ReturnType<typeof readRenderedPaletteSnapshot>>,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): void {
  const colors = spec[mode];
  if (spec.id === 'ib-default') {
    const legacy = LEGACY_DEFAULT_DERIVED[mode];
    expect(snapshot.surface2).toBe(hexToCssRgb(legacy.surface2));
    expect(snapshot.surface3).toBe(hexToCssRgb(legacy.surface3));
    expect(snapshot.border).toBe(hexToCssRgb(legacy.border));
    expect(snapshot.borderStrong).toBe(hexToCssRgb(legacy.borderStrong));
    expect(snapshot.muted).toBe(hexToCssRgb(legacy.muted));
    expect(snapshot.primarySoft).toBe(mode === 'light' ? hexToCssRgb(legacy.primarySoft) : legacy.primarySoft);
    expect(snapshot.primaryBorder).toBe(mode === 'light' ? hexToCssRgb(legacy.primaryBorder) : legacy.primaryBorder);
    return;
  }

  expectCloseRgb(snapshot.surface2, mixSrgb(colors.ink, 0.04, colors.canvas), `${spec.id} ${mode} surface-2`);
  expectCloseRgb(snapshot.surface3, mixSrgb(colors.ink, 0.1, colors.canvas), `${spec.id} ${mode} surface-3`);
  expectCloseRgb(snapshot.border, mixSrgb(colors.ink, 0.16, colors.surface), `${spec.id} ${mode} border`);
  expectCloseRgb(snapshot.borderStrong, mixSrgb(colors.ink, 0.32, colors.surface), `${spec.id} ${mode} border-strong`);
  expectCloseRgb(snapshot.muted, mixSrgb(colors.ink, 0.72, colors.surface), `${spec.id} ${mode} muted`);
  const softRatio = mode === 'light' ? 0.09 : 0.18;
  expectCloseRgb(snapshot.primarySoft, mixSrgb(colors.primary, softRatio, colors.surface), `${spec.id} ${mode} primary-soft`);
  expectCloseRgb(snapshot.primaryBorder, mixSrgb(colors.primary, 0.38, colors.surface), `${spec.id} ${mode} primary-border`);
}
