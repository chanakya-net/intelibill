/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  IB_DEFAULT_PALETTE,
  IB_PALETTES,
  IB_THEME_APP_ID,
  IB_THEME_STORAGE_KEY,
  IbAutocompleteComponent,
  IbCommandPaletteComponent,
  IbConfirmHostComponent,
  IbConfirmService,
  IbDataTableComponent,
  IbDialogComponent,
  IbSelectComponent,
  IbShortcutRegistryService,
  IbThemeService,
  IbThemeToggleComponent,
  ibPaletteStorageKey,
  type IbPaletteId,
  type IbThemePreference,
  type IbTableColumn,
} from '@intelibill/ui';
import { requiredValue } from '../../../tests/helpers/required-value';

interface SampleRow {
  id: string;
  name: string;
  amount: number;
}

@Component({
  standalone: true,
  imports: [IbDataTableComponent],
  template: `
    <ib-data-table [rows]="rows()" [columns]="columns">
      <p ibTableEmpty class="empty-marker">Nothing here</p>
    </ib-data-table>
  `,
})
class TableHostComponent {
  readonly rows = signal<SampleRow[]>([
    { id: '1', name: 'Sugar', amount: 120 },
    { id: '2', name: 'Atta', amount: 450 },
  ]);
  readonly columns: IbTableColumn<SampleRow>[] = [
    { id: 'name', header: 'Name', sortable: true, cell: (row) => row.name },
    { id: 'amount', header: 'Amount', align: 'right', sortable: true, cell: (row) => row.amount },
  ];
}

@Component({
  standalone: true,
  imports: [IbAutocompleteComponent],
  template: `
    <ib-autocomplete
      listId="test-ac-list"
      [options]="options()"
      [value]="value()"
      [filterLocally]="false"
      [showToggle]="false"
      (selected)="onSelected($event)"
    >
      <input type="text" class="ib-input" [value]="value()" />
    </ib-autocomplete>
  `,
})
class AutocompleteHostComponent {
  readonly options = signal<string[]>(['Cold-Pressed Oil', 'Filter Coffee', 'Jaggery Powder']);
  readonly value = signal('');
  readonly picked = vi.fn();

  onSelected(option: string): void {
    this.value.set(option);
    this.picked(option);
  }
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('@intelibill/ui foundation', () => {
  const storage = new Map<string, string>();
  const mockStorage: Storage = {
    get length() {
      return storage.size;
    },
    clear: () => storage.clear(),
    getItem: (key: string) => storage.get(key) ?? null,
    key: (index: number) => Array.from(storage.keys())[index] ?? null,
    removeItem: (key: string) => {
      storage.delete(key);
    },
    setItem: (key: string, value: string) => {
      storage.set(key, value);
    },
  };

  beforeEach(() => {
    storage.clear();
    Object.defineProperty(window, 'localStorage', { value: mockStorage, configurable: true });
    delete document.documentElement.dataset['theme'];
    delete document.documentElement.dataset['palette'];
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    document.querySelector('meta[name="theme-color"]')?.remove();
    document.documentElement.classList.remove('dark');
    document.documentElement.style.removeProperty('--ib-startup-canvas');
    document.documentElement.style.removeProperty('color-scheme');
    storage.clear();
  });

  it('defaults IbThemeService to system and persists explicit dark/light preferences', () => {
    const service = TestBed.inject(IbThemeService);
    expect(service.preference()).toBe('system');

    service.setPreference('dark');
    expect(service.preference()).toBe('dark');
    expect(service.resolvedTheme()).toBe('dark');
    expect(service.isDark()).toBe(true);
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(window.localStorage.getItem(IB_THEME_STORAGE_KEY)).toBe('dark');

    service.setPreference('light');
    expect(service.resolvedTheme()).toBe('light');
    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(window.localStorage.getItem(IB_THEME_STORAGE_KEY)).toBe('light');
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('Merchant palette preference and legacy callers (table-driven)', () => {
    const MERCHANT_PALETTE_KEY = ibPaletteStorageKey('merchant');
    const LICENSING_PALETTE_KEY = ibPaletteStorageKey('licensing');
    let originalMatchMedia: typeof window.matchMedia;

    function mockMatchMedia(initialDark: boolean) {
      let matches = initialDark;
      const listeners = new Set<(event: MediaQueryListEvent) => void>();
      const query = {
        get matches() {
          return matches;
        },
        media: '(prefers-color-scheme: dark)',
        addEventListener: vi.fn((_type: string, listener: (event: MediaQueryListEvent) => void) => {
          listeners.add(listener);
        }),
        removeEventListener: vi.fn((_type: string, listener: (event: MediaQueryListEvent) => void) => {
          listeners.delete(listener);
        }),
      };
      Object.defineProperty(window, 'matchMedia', {
        value: vi.fn(() => query),
        configurable: true,
      });
      return {
        emit(nextDark: boolean) {
          matches = nextDark;
          for (const listener of [...listeners]) {
            listener({ matches: nextDark } as MediaQueryListEvent);
          }
        },
        listenerCount: () => listeners.size,
      };
    }

    beforeEach(() => {
      originalMatchMedia = window.matchMedia;
    });

    afterEach(() => {
      Object.defineProperty(window, 'matchMedia', { value: originalMatchMedia, configurable: true });
    });

    it('exposes an immutable canonical palette catalogue and app-scoped keys', () => {
      expect(Object.isFrozen(IB_PALETTES)).toBe(true);
      expect(IB_PALETTES.map((entry) => [entry.id, entry.name])).toEqual([
        ['ib-default', 'IB-Default'],
        ['indigo-ink', 'Indigo Ink'],
        ['cobalt', 'Cobalt'],
        ['graphite', 'Graphite'],
        ['lagoon', 'Lagoon'],
      ]);
      expect(MERCHANT_PALETTE_KEY).toBe('intelibill.merchant.palette.v1');
      expect(LICENSING_PALETTE_KEY).toBe('intelibill.licensing.palette.v1');
    });

    const restorationCases: ReadonlyArray<{
      readonly label: string;
      readonly appId: 'merchant' | null;
      readonly osDark: boolean;
      readonly saved: Readonly<Record<string, string>>;
      readonly expectedPreference: IbThemePreference;
      readonly expectedResolved: 'light' | 'dark';
      readonly expectedPalette: IbPaletteId;
    }> = [
      {
        label: 'fresh Merchant profile on light OS',
        appId: 'merchant',
        osDark: false,
        saved: {},
        expectedPreference: 'system',
        expectedResolved: 'light',
        expectedPalette: 'ib-default',
      },
      {
        label: 'fresh Merchant profile on dark OS',
        appId: 'merchant',
        osDark: true,
        saved: {},
        expectedPreference: 'system',
        expectedResolved: 'dark',
        expectedPalette: 'ib-default',
      },
      {
        label: 'returning Dark-only profile without palette key',
        appId: 'merchant',
        osDark: false,
        saved: { [IB_THEME_STORAGE_KEY]: 'dark' },
        expectedPreference: 'dark',
        expectedResolved: 'dark',
        expectedPalette: 'ib-default',
      },
      {
        label: 'returning Merchant profile with saved Lagoon and Dark',
        appId: 'merchant',
        osDark: false,
        saved: { [IB_THEME_STORAGE_KEY]: 'dark', [MERCHANT_PALETTE_KEY]: 'lagoon' },
        expectedPreference: 'dark',
        expectedResolved: 'dark',
        expectedPalette: 'lagoon',
      },
      {
        label: 'invalid Merchant palette value falls back to IB-Default',
        appId: 'merchant',
        osDark: false,
        saved: { [MERCHANT_PALETTE_KEY]: 'sunset-neon' },
        expectedPreference: 'system',
        expectedResolved: 'light',
        expectedPalette: 'ib-default',
      },
      {
        label: 'other app palette key does not leak into Merchant',
        appId: 'merchant',
        osDark: false,
        saved: { [LICENSING_PALETTE_KEY]: 'cobalt' },
        expectedPreference: 'system',
        expectedResolved: 'light',
        expectedPalette: 'ib-default',
      },
      {
        label: 'unconfigured consumer without app identity ignores Merchant palette key',
        appId: null,
        osDark: false,
        saved: { [MERCHANT_PALETTE_KEY]: 'cobalt', [IB_THEME_STORAGE_KEY]: 'dark' },
        expectedPreference: 'dark',
        expectedResolved: 'dark',
        expectedPalette: 'ib-default',
      },
    ];

    for (const testCase of restorationCases) {
      it(`restores ${testCase.label}`, () => {
        mockMatchMedia(testCase.osDark);
        for (const [key, value] of Object.entries(testCase.saved)) {
          storage.set(key, value);
        }
        if (testCase.appId) {
          TestBed.configureTestingModule({
            providers: [{ provide: IB_THEME_APP_ID, useValue: testCase.appId }],
          });
        }

        const service = TestBed.inject(IbThemeService);
        expect(service.paletteEnabled).toBe(testCase.appId !== null);
        expect(service.preference()).toBe(testCase.expectedPreference);
        expect(service.resolvedTheme()).toBe(testCase.expectedResolved);
        expect(service.palette()).toBe(testCase.expectedPalette);
        expect(document.documentElement.dataset['theme']).toBe(testCase.expectedResolved);
        expect(document.documentElement.dataset['palette']).toBe(testCase.expectedPalette);
      });
    }

    it('keeps brightness and palette independent across updates and service recreation', () => {
      mockMatchMedia(false);
      TestBed.configureTestingModule({
        providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
      });

      const first = TestBed.inject(IbThemeService);
      first.setPalette('indigo-ink');
      expect(first.preference()).toBe('system');
      expect(first.palette()).toBe('indigo-ink');
      expect(storage.get(MERCHANT_PALETTE_KEY)).toBe('indigo-ink');
      expect(storage.has(IB_THEME_STORAGE_KEY)).toBe(false);

      first.setPreference('dark');
      expect(first.palette()).toBe('indigo-ink');
      expect(storage.get(IB_THEME_STORAGE_KEY)).toBe('dark');
      expect(storage.get(MERCHANT_PALETTE_KEY)).toBe('indigo-ink');

      first.setPalette('invalid-palette' as IbPaletteId);
      expect(first.palette()).toBe(IB_DEFAULT_PALETTE);
      expect(storage.get(MERCHANT_PALETTE_KEY)).toBe(IB_DEFAULT_PALETTE);

      first.setPalette('cobalt');
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
      });
      const recreated = TestBed.inject(IbThemeService);
      expect(recreated.preference()).toBe('dark');
      expect(recreated.palette()).toBe('cobalt');
    });

    it('falls back to System instead of persisting an invalid mode', () => {
      mockMatchMedia(true);
      const service = TestBed.inject(IbThemeService);
      service.setPreference('invalid' as IbThemePreference);

      expect(service.preference()).toBe('system');
      expect(service.resolvedTheme()).toBe('dark');
      expect(storage.get(IB_THEME_STORAGE_KEY)).toBe('system');
    });

    it('survives unreadable storage, unavailable writer, and missing app identity writes', () => {
      mockMatchMedia(false);
      const throwingStorage: Storage = {
        ...mockStorage,
        getItem: () => {
          throw new DOMException('Blocked', 'SecurityError');
        },
        setItem: () => {
          throw new DOMException('Quota exceeded', 'QuotaExceededError');
        },
      };
      Object.defineProperty(window, 'localStorage', { value: throwingStorage, configurable: true });
      TestBed.configureTestingModule({
        providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
      });

      const service = TestBed.inject(IbThemeService);
      expect(service.preference()).toBe('system');
      expect(service.palette()).toBe('ib-default');

      service.setPalette('graphite');
      expect(service.palette()).toBe('graphite');
      expect(document.documentElement.dataset['palette']).toBe('graphite');

      TestBed.resetTestingModule();
      const setItemSpy = vi.spyOn(mockStorage, 'setItem');
      Object.defineProperty(window, 'localStorage', { value: mockStorage, configurable: true });
      const unconfigured = TestBed.inject(IbThemeService);
      setItemSpy.mockClear();
      unconfigured.setPalette('cobalt');
      expect(setItemSpy).not.toHaveBeenCalled();
      setItemSpy.mockRestore();
    });

    function dispatchStorage(
      key: string | null,
      newValue: string | null,
      storageArea: Storage | null = window.localStorage,
    ): void {
      const event = new StorageEvent('storage', { key, newValue });
      Object.defineProperty(event, 'storageArea', { value: storageArea, configurable: true });
      window.dispatchEvent(event);
    }

    function simulateRemoteStorage(key: string | null, newValue: string | null): void {
      if (key === null) {
        storage.clear();
      } else if (newValue === null) {
        storage.delete(key);
      } else {
        storage.set(key, newValue);
      }
      dispatchStorage(key, newValue);
    }

    it('reacts to storage and matchMedia events without writing back and cleans up on destroy', () => {
      const media = mockMatchMedia(false);
      const setItemSpy = vi.spyOn(mockStorage, 'setItem');
      TestBed.configureTestingModule({
        providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
      });
      const meta = document.createElement('meta');
      meta.name = 'theme-color';
      document.head.append(meta);
      const service = TestBed.inject(IbThemeService);
      setItemSpy.mockClear();

      simulateRemoteStorage(MERCHANT_PALETTE_KEY, 'cobalt');
      expect(service.palette()).toBe('cobalt');
      expect(document.documentElement.dataset['palette']).toBe('cobalt');
      expect(meta.content).toBe('#edf2fc');
      expect(setItemSpy).not.toHaveBeenCalled();

      simulateRemoteStorage(LICENSING_PALETTE_KEY, 'lagoon');
      expect(service.palette()).toBe('cobalt');

      dispatchStorage(MERCHANT_PALETTE_KEY, 'graphite', window.sessionStorage);
      expect(service.palette()).toBe('cobalt');

      media.emit(true);
      expect(service.preference()).toBe('system');
      expect(service.resolvedTheme()).toBe('dark');
      expect(service.palette()).toBe('cobalt');
      expect(document.documentElement.classList.contains('dark')).toBe(true);
      expect(document.documentElement.style.getPropertyValue('--ib-startup-canvas')).toBe('#10192b');
      expect(meta.content).toBe('#10192b');
      expect(setItemSpy).not.toHaveBeenCalled();

      simulateRemoteStorage(MERCHANT_PALETTE_KEY, null);
      expect(service.palette()).toBe('ib-default');
      expect(meta.content).toBe('#0f1115');
      expect(setItemSpy).not.toHaveBeenCalled();

      simulateRemoteStorage(IB_THEME_STORAGE_KEY, 'light');
      simulateRemoteStorage(MERCHANT_PALETTE_KEY, 'lagoon');
      expect(service.preference()).toBe('light');
      expect(service.palette()).toBe('lagoon');

      simulateRemoteStorage(null, null);
      expect(service.preference()).toBe('system');
      expect(service.palette()).toBe('ib-default');
      expect(setItemSpy).not.toHaveBeenCalled();

      TestBed.resetTestingModule();
      expect(media.listenerCount()).toBe(0);
      simulateRemoteStorage(MERCHANT_PALETTE_KEY, 'cobalt');
      expect(document.documentElement.dataset['palette']).toBe('ib-default');
      setItemSpy.mockRestore();
    });

    it('reconciles queued stale and clear storage notifications against persisted values without writeback', () => {
      mockMatchMedia(false);
      const setItemSpy = vi.spyOn(mockStorage, 'setItem');
      TestBed.configureTestingModule({
        providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
      });
      const service = TestBed.inject(IbThemeService);
      service.setPreference('dark');
      service.setPalette('lagoon');
      setItemSpy.mockClear();

      dispatchStorage(MERCHANT_PALETTE_KEY, 'cobalt');
      expect(service.palette()).toBe('lagoon');
      expect(document.documentElement.dataset['palette']).toBe('lagoon');
      expect(setItemSpy).not.toHaveBeenCalled();

      dispatchStorage(IB_THEME_STORAGE_KEY, 'light');
      expect(service.preference()).toBe('dark');
      expect(document.documentElement.dataset['theme']).toBe('dark');
      expect(setItemSpy).not.toHaveBeenCalled();

      dispatchStorage(null, null);
      expect(service.palette()).toBe('lagoon');
      expect(service.preference()).toBe('dark');
      expect(document.documentElement.dataset['palette']).toBe('lagoon');
      expect(document.documentElement.dataset['theme']).toBe('dark');
      expect(setItemSpy).not.toHaveBeenCalled();

      const blockedStorage: Storage = {
        ...mockStorage,
        getItem: () => {
          throw new DOMException('Blocked', 'SecurityError');
        },
      };
      Object.defineProperty(window, 'localStorage', { value: blockedStorage, configurable: true });
      dispatchStorage(MERCHANT_PALETTE_KEY, 'cobalt', null);
      dispatchStorage(IB_THEME_STORAGE_KEY, 'light', null);
      dispatchStorage(null, null, null);
      expect(service.palette()).toBe('lagoon');
      expect(service.preference()).toBe('dark');
      expect(setItemSpy).not.toHaveBeenCalled();
      setItemSpy.mockRestore();
    });

    it('keeps unconfigured IbThemeToggleComponent in legacy cycle and segmented modes', () => {
      mockMatchMedia(false);
      const cycleFixture = TestBed.createComponent(IbThemeToggleComponent);
      cycleFixture.componentRef.setInput('mode', 'cycle');
      cycleFixture.componentRef.setInput('ariaLabel', 'Switch theme');
      cycleFixture.componentRef.setInput('lightLabel', 'Light');
      cycleFixture.componentRef.setInput('darkLabel', 'Dark');
      cycleFixture.componentRef.setInput('systemLabel', 'System');
      cycleFixture.detectChanges();

      const button = cycleFixture.nativeElement.querySelector('button') as HTMLButtonElement;
      expect(button.getAttribute('aria-haspopup')).toBeNull();
      expect(cycleFixture.nativeElement.querySelector('[role="combobox"]')).toBeNull();
      const service = TestBed.inject(IbThemeService);
      button.click();
      expect(service.preference()).toBe('light');
      button.click();
      expect(service.preference()).toBe('dark');
      button.click();
      expect(service.preference()).toBe('system');
      expect(storage.has(MERCHANT_PALETTE_KEY)).toBe(false);
      expect(storage.has(LICENSING_PALETTE_KEY)).toBe(false);
      cycleFixture.destroy();

      const segFixture = TestBed.createComponent(IbThemeToggleComponent);
      segFixture.componentRef.setInput('mode', 'segmented');
      segFixture.componentRef.setInput('ariaLabel', 'Theme');
      segFixture.componentRef.setInput('lightLabel', 'Light');
      segFixture.componentRef.setInput('darkLabel', 'Dark');
      segFixture.componentRef.setInput('systemLabel', 'System');
      segFixture.detectChanges();

      expect(segFixture.nativeElement.querySelector('[role="group"]')).toBeTruthy();
      expect(segFixture.nativeElement.querySelector('[role="combobox"]')).toBeNull();
      segFixture.destroy();
    });

    async function withSelectDomStubs(run: () => Promise<void>): Promise<void> {
      const origScrollIntoView = HTMLElement.prototype.scrollIntoView;
      const origResizeObserver = globalThis.ResizeObserver;
      HTMLElement.prototype.scrollIntoView = vi.fn();
      globalThis.ResizeObserver = class {
        observe(): void {}
        unobserve(): void {}
        disconnect(): void {}
      } as typeof ResizeObserver;
      try {
        await run();
      } finally {
        HTMLElement.prototype.scrollIntoView = origScrollIntoView;
        globalThis.ResizeObserver = origResizeObserver;
      }
    }

    it('exposes a named listbox without a dialog wrapper for IbSelectComponent', async () => {
      await withSelectDomStubs(async () => {
        mockMatchMedia(false);
        const fixture = TestBed.createComponent(IbSelectComponent<number>);
        fixture.componentRef.setInput('triggerId', 'sales-page-size');
        fixture.componentRef.setInput('ariaLabel', 'Rows per page');
        fixture.componentRef.setInput('options', [
          { label: '20', value: 20 },
          { label: '50', value: 50 },
        ]);
        fixture.componentRef.setInput('value', 20);
        fixture.detectChanges();

        (fixture.nativeElement.querySelector('button[role="combobox"]') as HTMLButtonElement).click();
        fixture.detectChanges();
        await fixture.whenStable();

        const listbox = document.querySelector('[role="listbox"]') as HTMLElement | null;
        expect(listbox?.getAttribute('aria-label')).toBe('Rows per page');
        expect(listbox?.querySelector('[role="option"][aria-selected="true"]')?.textContent?.trim()).toBe('20');
        expect(document.querySelectorAll('[role="dialog"]').length).toBe(0);
        fixture.destroy();
      });
    });

    it('exposes a localized swatch bar without a nested listbox in inline and compact palette pickers', async () => {
      await withSelectDomStubs(async () => {
        mockMatchMedia(false);
        TestBed.configureTestingModule({
          providers: [{ provide: IB_THEME_APP_ID, useValue: 'merchant' }],
        });

        const inlineFixture = TestBed.createComponent(IbThemeToggleComponent);
        inlineFixture.componentRef.setInput('mode', 'segmented');
        inlineFixture.componentRef.setInput('ariaLabel', 'थीम');
        inlineFixture.componentRef.setInput('modeLabel', 'थीम');
        inlineFixture.componentRef.setInput('paletteLabel', 'रंग पैलेट');
        inlineFixture.componentRef.setInput('lightLabel', 'लाइट');
        inlineFixture.componentRef.setInput('darkLabel', 'डार्क');
        inlineFixture.componentRef.setInput('systemLabel', 'सिस्टम');
        inlineFixture.detectChanges();

        const inlineBar = inlineFixture.nativeElement.querySelector('.ib-palette-bar') as HTMLElement | null;
        expect(inlineBar?.getAttribute('aria-label')).toBe('रंग पैलेट');
        const inlineSwatches = Array.from(inlineBar?.querySelectorAll<HTMLButtonElement>('button') ?? []);
        expect(inlineSwatches.map((btn) => btn.getAttribute('aria-label'))).toEqual([
          'IB-Default',
          'Indigo Ink',
          'Cobalt',
          'Graphite',
          'Lagoon',
        ]);
        expect(inlineSwatches[0]?.getAttribute('aria-pressed')).toBe('true');
        expect(inlineFixture.nativeElement.querySelector('.ib-theme-field__value')?.textContent?.trim()).toBe(
          'IB-Default',
        );
        expect(document.querySelectorAll('[role="dialog"]').length).toBe(0);
        inlineFixture.destroy();

        const compactFixture = TestBed.createComponent(IbThemeToggleComponent);
        compactFixture.componentRef.setInput('mode', 'cycle');
        compactFixture.componentRef.setInput('ariaLabel', 'रूप-रंग');
        compactFixture.componentRef.setInput('appearanceLabel', 'रूप-रंग');
        compactFixture.componentRef.setInput('modeLabel', 'थीम');
        compactFixture.componentRef.setInput('paletteLabel', 'रंग पैलेट');
        compactFixture.componentRef.setInput('lightLabel', 'लाइट');
        compactFixture.componentRef.setInput('darkLabel', 'डार्क');
        compactFixture.componentRef.setInput('systemLabel', 'सिस्टम');
        compactFixture.detectChanges();

        (compactFixture.nativeElement.querySelector('button.ib-theme-trigger') as HTMLButtonElement).click();
        compactFixture.detectChanges();
        await compactFixture.whenStable();

        const dialogs = Array.from(document.querySelectorAll<HTMLElement>('[role="dialog"]'));
        expect(dialogs.map((dialog) => dialog.getAttribute('aria-label'))).toEqual(['रूप-रंग']);
        const popoverBar = document.querySelector<HTMLElement>('.ib-theme-popover .ib-palette-bar');
        expect(popoverBar?.getAttribute('aria-label')).toBe('रंग पैलेट');
        const indigoBtn = popoverBar?.querySelector<HTMLButtonElement>('button[aria-label="Indigo Ink"]');
        indigoBtn?.click();
        compactFixture.detectChanges();
        expect(indigoBtn?.getAttribute('aria-pressed')).toBe('true');
        expect(document.querySelector('.ib-theme-popover .ib-theme-field__value')?.textContent?.trim()).toBe(
          'Indigo Ink',
        );
        expect(document.querySelectorAll('[role="listbox"]').length).toBe(0);
        compactFixture.destroy();
      });
    });
  });

  it('fires registered shortcuts, opens palette/cheatsheet, and respects editable targets', () => {
    const registry = TestBed.inject(IbShortcutRegistryService);
    const onNewSale = vi.fn();
    const onSearch = vi.fn();

    const unregister = registry.registerMany([
      { id: 'pos', keys: 'F2', label: 'New Sale', group: 'POS', run: onNewSale },
      { id: 'search', keys: '/', label: 'Search', group: 'List', run: onSearch },
    ]);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'F2', bubbles: true }));
    expect(onNewSale).toHaveBeenCalledTimes(1);

    const inputEl = document.createElement('input');
    document.body.append(inputEl);
    inputEl.dispatchEvent(new KeyboardEvent('keydown', { key: '/', bubbles: true }));
    expect(onSearch).not.toHaveBeenCalled();

    inputEl.dispatchEvent(new KeyboardEvent('keydown', { key: 'F2', bubbles: true }));
    expect(onNewSale).toHaveBeenCalledTimes(2);
    inputEl.remove();

    window.dispatchEvent(new KeyboardEvent('keydown', { key: '/', bubbles: true }));
    expect(onSearch).toHaveBeenCalledTimes(1);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: '?', shiftKey: true, bubbles: true }));
    expect(registry.cheatsheetOpen()).toBe(true);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(registry.cheatsheetOpen()).toBe(false);

    const onDashboard = vi.fn();
    const unregisterNav = registry.register({
      id: 'nav-dashboard',
      keys: 'Alt+Shift+D',
      label: 'Dashboard',
      group: 'Navigation',
      run: onDashboard,
    });
    // macOS Option+Shift+D emits a composed glyph ("Î") in event.key while event.code stays "KeyD".
    const macEvent = new KeyboardEvent('keydown', {
      key: 'Î',
      code: 'KeyD',
      altKey: true,
      shiftKey: true,
      bubbles: true,
      cancelable: true,
    });
    window.dispatchEvent(macEvent);
    expect(onDashboard).toHaveBeenCalledTimes(1);
    expect(macEvent.defaultPrevented).toBe(true);

    // Browser/OS shortcuts (e.g. Cmd+Shift+I / Cmd+Option+I / Cmd+P) must never be intercepted.
    const cmdShiftI = new KeyboardEvent('keydown', {
      key: 'I',
      code: 'KeyI',
      metaKey: true,
      shiftKey: true,
      bubbles: true,
      cancelable: true,
    });
    window.dispatchEvent(cmdShiftI);
    expect(cmdShiftI.defaultPrevented).toBe(false);
    unregisterNav();

    unregister();
  });

  it('sorts rows in IbDataTableComponent and renders empty slot when empty', () => {
    const fixture = TestBed.createComponent(TableHostComponent);
    fixture.detectChanges();

    const sortButtons = fixture.nativeElement.querySelectorAll('.ib-table__sort-btn') as NodeListOf<HTMLButtonElement>;
    sortButtons[0].click();
    fixture.detectChanges();

    const firstRowName = fixture.nativeElement.querySelector('tbody tr td')?.textContent?.trim();
    expect(firstRowName).toBe('Atta');

    fixture.componentInstance.rows.set([]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.empty-marker')?.textContent?.trim()).toBe('Nothing here');
  });

  it('opens IbDialogComponent via Spartan BrnDialog and emits closed on Escape', async () => {
    const fixture = TestBed.createComponent(IbDialogComponent);
    fixture.componentRef.setInput('open', true);
    fixture.componentRef.setInput('title', 'Edit Product');
    fixture.componentRef.setInput('closeLabel', 'Close');
    const closedSpy = vi.fn();
    fixture.componentInstance.closed.subscribe(closedSpy);
    fixture.detectChanges();
    await fixture.whenStable();

    const dialog = document.querySelector('[role="dialog"]') as HTMLElement | null;
    expect(dialog).toBeTruthy();
    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(closedSpy).toHaveBeenCalledTimes(1);
    fixture.destroy();
  });

  it('resolves IbConfirmService promise from Spartan BrnAlertDialog buttons', async () => {
    const confirmService = TestBed.inject(IbConfirmService);
    const fixture = TestBed.createComponent(IbConfirmHostComponent);
    fixture.detectChanges();

    const decision = confirmService.confirm({
      title: 'Delete item?',
      message: 'This cannot be undone.',
      confirmLabel: 'Delete',
      cancelLabel: 'Cancel',
      tone: 'danger',
    });
    fixture.detectChanges();
    await fixture.whenStable();

    const alertDialog = document.querySelector('[role="alertdialog"]') as HTMLElement | null;
    expect(alertDialog).toBeTruthy();
    const buttons = requiredValue(alertDialog).querySelectorAll('footer button') as NodeListOf<HTMLButtonElement>;
    expect(buttons.length).toBe(2);
    buttons[1].click();
    fixture.detectChanges();
    expect(await decision).toBe(true);
    fixture.destroy();
  });

  it('navigates grouped Spartan BrnCommand items with ArrowDown/ArrowUp, scrolls, and runs Enter', async () => {
    const scrollSpy = vi.fn();
    const origScrollIntoView = HTMLElement.prototype.scrollIntoView;
    HTMLElement.prototype.scrollIntoView = scrollSpy;
    try {
      const registry = TestBed.inject(IbShortcutRegistryService);
      const runSecond = vi.fn();
      const unregister = registry.registerCommands([
        { id: 'a1', label: 'Dashboard', group: 'Counter', run: vi.fn() },
        { id: 'b1', label: 'Products', group: 'Stock', run: vi.fn() },
        { id: 'a2', label: 'Sales', group: 'Counter', run: runSecond },
      ]);

      const fixture = TestBed.createComponent(IbCommandPaletteComponent);
      fixture.componentRef.setInput('ariaLabel', 'Command Palette');
      registry.openPalette();
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();

      const commandRoot = document.querySelector('.ib-cmdk') as HTMLElement;
      expect(commandRoot).toBeTruthy();
      const input = commandRoot.querySelector('input[brnCommandInput]') as HTMLInputElement;
      const options = Array.from(commandRoot.querySelectorAll<HTMLElement>('[role="option"]'));
      expect(options.map((el) => el.textContent?.trim())).toEqual(['Dashboard', 'Sales', 'Products']);
      expect(options[0].getAttribute('data-selected')).toBe('true');
      scrollSpy.mockClear();

      input.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'ArrowDown', keyCode: 40, bubbles: true, cancelable: true }),
      );
      fixture.detectChanges();
      expect(options[1].getAttribute('data-selected')).toBe('true');
      expect(scrollSpy).toHaveBeenCalledWith({ block: 'nearest' });

      input.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'ArrowUp', keyCode: 38, bubbles: true, cancelable: true }),
      );
      fixture.detectChanges();
      expect(options[0].getAttribute('data-selected')).toBe('true');

      input.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'ArrowDown', keyCode: 40, bubbles: true, cancelable: true }),
      );
      fixture.detectChanges();
      input.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'Enter', keyCode: 13, bubbles: true, cancelable: true }),
      );
      fixture.detectChanges();
      expect(runSecond).toHaveBeenCalledTimes(1);
      expect(registry.paletteOpen()).toBe(false);

      unregister();
      fixture.destroy();
    } finally {
      HTMLElement.prototype.scrollIntoView = origScrollIntoView;
    }
  });

  it('navigates IbAutocompleteComponent options with ArrowDown/ArrowUp, scrolls, and selects with Enter', async () => {
    const scrollSpy = vi.fn();
    const origScrollIntoView = HTMLElement.prototype.scrollIntoView;
    HTMLElement.prototype.scrollIntoView = scrollSpy;
    try {
      const fixture = TestBed.createComponent(AutocompleteHostComponent);
      fixture.detectChanges();

      const input = fixture.nativeElement.querySelector('input') as HTMLInputElement;
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      fixture.detectChanges();
      await fixture.whenStable();

      const list = document.getElementById('test-ac-list') as HTMLElement;
      expect(list).toBeTruthy();
      const options = Array.from(list.querySelectorAll<HTMLElement>('[role="option"]'));
      expect(options.map((el) => el.textContent?.trim())).toEqual([
        'Cold-Pressed Oil',
        'Filter Coffee',
        'Jaggery Powder',
      ]);

      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
      fixture.detectChanges();
      await Promise.resolve();
      expect(options[0].hasAttribute('data-highlighted')).toBe(true);
      expect(scrollSpy).toHaveBeenCalledWith({ block: 'nearest' });

      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
      fixture.detectChanges();
      expect(options[1].hasAttribute('data-highlighted')).toBe(true);

      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true, cancelable: true }));
      fixture.detectChanges();
      expect(options[0].hasAttribute('data-highlighted')).toBe(true);

      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
      fixture.detectChanges();
      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
      fixture.detectChanges();
      expect(fixture.componentInstance.picked).toHaveBeenCalledWith('Filter Coffee');
      expect(fixture.componentInstance.value()).toBe('Filter Coffee');
      fixture.destroy();
    } finally {
      HTMLElement.prototype.scrollIntoView = origScrollIntoView;
    }
  });
});
