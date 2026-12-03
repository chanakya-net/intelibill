import { DOCUMENT } from '@angular/common';
import { DestroyRef, InjectionToken, Injectable, computed, inject, signal } from '@angular/core';

export type IbThemePreference = 'system' | 'light' | 'dark';
export type IbResolvedTheme = 'light' | 'dark';
export type IbThemeAppId = 'merchant' | 'licensing';

export const IB_PALETTES = /* @__PURE__ */ Object.freeze([
  /* @__PURE__ */ Object.freeze({ id: 'ib-default', name: 'IB-Default' } as const),
  /* @__PURE__ */ Object.freeze({ id: 'indigo-ink', name: 'Indigo Ink' } as const),
  /* @__PURE__ */ Object.freeze({ id: 'cobalt', name: 'Cobalt' } as const),
  /* @__PURE__ */ Object.freeze({ id: 'graphite', name: 'Graphite' } as const),
  /* @__PURE__ */ Object.freeze({ id: 'lagoon', name: 'Lagoon' } as const),
] as const);

export type IbPaletteDefinition = (typeof IB_PALETTES)[number];
export type IbPaletteId = IbPaletteDefinition['id'];

export const IB_DEFAULT_PALETTE: IbPaletteId = 'ib-default';
export const IB_THEME_STORAGE_KEY = 'intelibill.theme.v1';
export const IB_THEME_APP_ID = /* @__PURE__ */ new InjectionToken<IbThemeAppId>('IB_THEME_APP_ID');

const LIGHT_THEME_COLOR = '#f7f7f5';
const DARK_THEME_COLOR = '#0f1115';
const PALETTE_IDS: ReadonlySet<string> = /* @__PURE__ */ new Set(
  IB_PALETTES.map((entry) => entry.id),
);

export function ibPaletteStorageKey(appId: IbThemeAppId): string {
  return `intelibill.${appId}.palette.v1`;
}

function isThemePreference(value: unknown): value is IbThemePreference {
  return value === 'system' || value === 'light' || value === 'dark';
}

function isPaletteId(value: unknown): value is IbPaletteId {
  return typeof value === 'string' && PALETTE_IDS.has(value);
}

@Injectable({ providedIn: 'root' })
export class IbThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly appId = inject(IB_THEME_APP_ID, { optional: true });
  private readonly paletteStorageKey = this.appId ? ibPaletteStorageKey(this.appId) : null;

  private readonly preferenceSignal = signal<IbThemePreference>(this.readStoredPreference());
  private readonly paletteSignal = signal<IbPaletteId>(this.readStoredPalette());
  private readonly systemDarkSignal = signal<boolean>(this.readSystemDark());

  readonly paletteEnabled = this.appId !== null;
  readonly preference = this.preferenceSignal.asReadonly();
  readonly palette = this.paletteSignal.asReadonly();
  readonly resolvedTheme = computed<IbResolvedTheme>(() => {
    const pref = this.preferenceSignal();
    if (pref === 'system') {
      return this.systemDarkSignal() ? 'dark' : 'light';
    }
    return pref;
  });
  readonly isDark = computed(() => this.resolvedTheme() === 'dark');

  constructor() {
    this.applyTheme(this.resolvedTheme(), this.paletteSignal());
    this.listenToSystemChanges();
    this.listenToStorageChanges();
  }

  setPreference(preference: IbThemePreference): void {
    this.preferenceSignal.set(preference);
    this.persistPreference(preference);
    this.applyTheme(this.resolvedTheme(), this.paletteSignal());
  }

  setPalette(palette: IbPaletteId): void {
    const next: IbPaletteId = isPaletteId(palette) ? palette : IB_DEFAULT_PALETTE;
    this.paletteSignal.set(next);
    this.persistPalette(next);
    this.applyTheme(this.resolvedTheme(), next);
  }

  cyclePreference(): IbThemePreference {
    const current = this.preferenceSignal();
    const next: IbThemePreference = current === 'system' ? 'light' : current === 'light' ? 'dark' : 'system';
    this.setPreference(next);
    return next;
  }

  private readStoredPreference(): IbThemePreference {
    try {
      const raw = this.document.defaultView?.localStorage?.getItem(IB_THEME_STORAGE_KEY);
      return isThemePreference(raw) ? raw : 'system';
    } catch {
      return 'system';
    }
  }

  private readStoredPalette(): IbPaletteId {
    if (!this.paletteStorageKey) {
      return IB_DEFAULT_PALETTE;
    }
    try {
      const raw = this.document.defaultView?.localStorage?.getItem(this.paletteStorageKey);
      return isPaletteId(raw) ? raw : IB_DEFAULT_PALETTE;
    } catch {
      return IB_DEFAULT_PALETTE;
    }
  }

  private persistPreference(preference: IbThemePreference): void {
    try {
      this.document.defaultView?.localStorage?.setItem(IB_THEME_STORAGE_KEY, preference);
    } catch {
      // Ignore private browsing or disabled storage.
    }
  }

  private persistPalette(palette: IbPaletteId): void {
    if (!this.paletteStorageKey) {
      return;
    }
    try {
      this.document.defaultView?.localStorage?.setItem(this.paletteStorageKey, palette);
    } catch {
      // Keep the in-memory palette when storage is blocked or full.
    }
  }

  private readSystemDark(): boolean {
    const win = this.document.defaultView;
    if (!win || typeof win.matchMedia !== 'function') {
      return false;
    }
    return win.matchMedia('(prefers-color-scheme: dark)').matches;
  }

  private listenToSystemChanges(): void {
    const win = this.document.defaultView;
    if (!win || typeof win.matchMedia !== 'function') {
      return;
    }
    const query = win.matchMedia('(prefers-color-scheme: dark)');
    const handler = (event: MediaQueryListEvent) => {
      this.systemDarkSignal.set(event.matches);
      this.applyTheme(this.resolvedTheme(), this.paletteSignal());
    };
    query.addEventListener('change', handler);
    this.destroyRef.onDestroy(() => query.removeEventListener('change', handler));
  }

  private listenToStorageChanges(): void {
    const win = this.document.defaultView;
    if (!win) {
      return;
    }
    const handler = (event: StorageEvent) => {
      if (this.isForeignStorageArea(win, event)) {
        return;
      }
      if (event.key === null) {
        this.preferenceSignal.set('system');
        if (this.paletteStorageKey) {
          this.paletteSignal.set(IB_DEFAULT_PALETTE);
        }
        this.applyTheme(this.resolvedTheme(), this.paletteSignal());
        return;
      }
      if (event.key === IB_THEME_STORAGE_KEY) {
        const next: IbThemePreference = isThemePreference(event.newValue) ? event.newValue : 'system';
        this.preferenceSignal.set(next);
        this.applyTheme(this.resolvedTheme(), this.paletteSignal());
        return;
      }
      if (this.paletteStorageKey && event.key === this.paletteStorageKey) {
        const next: IbPaletteId = isPaletteId(event.newValue) ? event.newValue : IB_DEFAULT_PALETTE;
        this.paletteSignal.set(next);
        this.applyTheme(this.resolvedTheme(), next);
      }
    };
    win.addEventListener('storage', handler);
    this.destroyRef.onDestroy(() => win.removeEventListener('storage', handler));
  }

  private isForeignStorageArea(win: Window, event: StorageEvent): boolean {
    if (event.storageArea === null) {
      return false;
    }
    try {
      return event.storageArea !== win.localStorage;
    } catch {
      return true;
    }
  }

  private applyTheme(resolved: IbResolvedTheme, palette: IbPaletteId): void {
    const root = this.document.documentElement;
    if (!root) {
      return;
    }
    root.dataset['theme'] = resolved;
    root.dataset['palette'] = palette;
    root.style.colorScheme = resolved;
    const themeColor = resolved === 'dark' ? DARK_THEME_COLOR : LIGHT_THEME_COLOR;
    const meta = this.document.querySelector('meta[name="theme-color"]:not([media])');
    if (meta) {
      meta.setAttribute('content', themeColor);
    }
  }
}
