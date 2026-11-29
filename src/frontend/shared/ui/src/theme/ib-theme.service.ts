import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';

export type IbThemePreference = 'system' | 'light' | 'dark';
export type IbResolvedTheme = 'light' | 'dark';

export const IB_THEME_STORAGE_KEY = 'intelibill.theme.v1';

const LIGHT_THEME_COLOR = '#f7f7f5';
const DARK_THEME_COLOR = '#0f1115';

function isThemePreference(value: unknown): value is IbThemePreference {
  return value === 'system' || value === 'light' || value === 'dark';
}

@Injectable({ providedIn: 'root' })
export class IbThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  private readonly preferenceSignal = signal<IbThemePreference>(this.readStoredPreference());
  private readonly systemDarkSignal = signal<boolean>(this.readSystemDark());

  readonly preference = this.preferenceSignal.asReadonly();
  readonly resolvedTheme = computed<IbResolvedTheme>(() => {
    const pref = this.preferenceSignal();
    if (pref === 'system') {
      return this.systemDarkSignal() ? 'dark' : 'light';
    }
    return pref;
  });
  readonly isDark = computed(() => this.resolvedTheme() === 'dark');

  constructor() {
    this.applyTheme(this.resolvedTheme());
    this.listenToSystemChanges();
    this.listenToStorageChanges();
  }

  setPreference(preference: IbThemePreference): void {
    this.preferenceSignal.set(preference);
    this.persistPreference(preference);
    this.applyTheme(this.resolvedTheme());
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

  private persistPreference(preference: IbThemePreference): void {
    try {
      this.document.defaultView?.localStorage?.setItem(IB_THEME_STORAGE_KEY, preference);
    } catch {
      // Ignore private browsing or disabled storage.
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
      this.applyTheme(this.resolvedTheme());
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
      if (event.key !== IB_THEME_STORAGE_KEY) {
        return;
      }
      const next: IbThemePreference = isThemePreference(event.newValue) ? event.newValue : 'system';
      this.preferenceSignal.set(next);
      this.applyTheme(this.resolvedTheme());
    };
    win.addEventListener('storage', handler);
    this.destroyRef.onDestroy(() => win.removeEventListener('storage', handler));
  }

  private applyTheme(resolved: IbResolvedTheme): void {
    const root = this.document.documentElement;
    if (!root) {
      return;
    }
    root.dataset['theme'] = resolved;
    root.style.colorScheme = resolved;
    const themeColor = resolved === 'dark' ? DARK_THEME_COLOR : LIGHT_THEME_COLOR;
    const meta = this.document.querySelector('meta[name="theme-color"]:not([media])');
    if (meta) {
      meta.setAttribute('content', themeColor);
    }
  }
}
