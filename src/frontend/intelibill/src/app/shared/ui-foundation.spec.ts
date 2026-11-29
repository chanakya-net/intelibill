import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  IB_THEME_STORAGE_KEY,
  IbAutocompleteComponent,
  IbCommandPaletteComponent,
  IbConfirmHostComponent,
  IbConfirmService,
  IbDataTableComponent,
  IbDialogComponent,
  IbShortcutRegistryService,
  IbThemeService,
  type IbTableColumn,
} from '@intelibill/ui';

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
  });

  afterEach(() => {
    TestBed.resetTestingModule();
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
    const buttons = alertDialog!.querySelectorAll('footer button') as NodeListOf<HTMLButtonElement>;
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
