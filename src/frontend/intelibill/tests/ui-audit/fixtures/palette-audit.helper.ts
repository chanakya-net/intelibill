import { expect, type Page } from '@playwright/test';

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

const STATUS_HEX = {
  light: { success: '#047857', warn: '#B45309', danger: '#BE123C', info: '#1D4ED8', activeStripe: '#C2410C' },
  dark: { success: '#10B981', warn: '#F59E0B', danger: '#F43F5E', info: '#60A5FA', activeStripe: '#E57A54' },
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

function parseRgbChannels(cssColor: string): [number, number, number] {
  const srgb = cssColor.match(/color\(srgb\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)/);
  if (srgb) {
    return [
      Math.round(Number(srgb[1]) * 255),
      Math.round(Number(srgb[2]) * 255),
      Math.round(Number(srgb[3]) * 255),
    ];
  }
  const match = cssColor.match(/rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)/);
  if (!match) {
    throw new Error(`Unexpected CSS color format: ${cssColor}`);
  }
  return [Math.round(Number(match[1])), Math.round(Number(match[2])), Math.round(Number(match[3]))];
}

function expectCloseRgb(actualCss: string, expected: [number, number, number], label: string): void {
  const actual = parseRgbChannels(actualCss);
  for (let i = 0; i < 3; i += 1) {
    expect(Math.abs(actual[i] - expected[i]), `${label} channel ${i}: actual ${actualCss} vs ${expected.join(',')}`).toBeLessThanOrEqual(2);
  }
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
    const shell = getComputedStyle(document.querySelector('.app-shell')!);
    const sidebar = getComputedStyle(document.querySelector('.shell-sidebar')!);
    const popover = getComputedStyle(document.querySelector('.ib-theme-popover')!);
    const primaryBtn = getComputedStyle(document.querySelector('.shell-new-sale-btn')!);
    const activeLink = document.querySelector('.shell-sidebar a.ib-nav-link.is-active')!;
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
  expect(snapshot.activeStripe).toBe(hexToCssRgb(status.activeStripe));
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
