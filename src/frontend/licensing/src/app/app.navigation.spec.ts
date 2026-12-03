import { ChangeDetectionStrategy, Component, type ValueProvider, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { IB_THEME_APP_ID, IB_THEME_STORAGE_KEY, ibPaletteStorageKey } from '@intelibill/ui/theme';
import { IbShortcutRegistryService } from '@intelibill/ui';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import bn from '../assets/i18n/bn-IN.json';
import en from '../assets/i18n/en-IN.json';
import gu from '../assets/i18n/gu-IN.json';
import hi from '../assets/i18n/hi-IN.json';
import kn from '../assets/i18n/kn-IN.json';
import ml from '../assets/i18n/ml-IN.json';
import mr from '../assets/i18n/mr-IN.json';
import ta from '../assets/i18n/ta-IN.json';
import te from '../assets/i18n/te-IN.json';
import { App } from './app';
import { appConfig } from './app.config';
import { ADMIN_SUPPORTED_LANGUAGE_CODES } from './core/i18n/admin-languages';
import { AdminSessionService } from './features/auth/admin-session.service';

@Component({
  selector: 'adm-overview-stub',
  template: '<h1 class="ib-page-title">Overview page</h1>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class OverviewStub {}

@Component({
  selector: 'adm-finance-stub',
  template: '<h1 class="ib-page-title">Finance queue</h1>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class FinanceStub {}

@Component({
  selector: 'adm-sign-in-stub',
  template: '<h1 class="ib-page-title">Sign in</h1>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class SignInStub {}

interface MediaStub {
  narrow: boolean;
  systemDark: boolean;
  narrowListeners: ((event: { matches: boolean }) => void)[];
  colorListeners: ((event: { matches: boolean }) => void)[];
}

interface RenderOptions {
  grants?: string[];
  state?: 'authenticated' | 'unauthenticated';
  url?: string;
}

const CANONICAL_PALETTES = ['IB-Default', 'Indigo Ink', 'Cobalt', 'Graphite', 'Lagoon'] as const;

const LOCALE_DICTS = {
  'en-IN': en,
  'hi-IN': hi,
  'ta-IN': ta,
  'te-IN': te,
  'bn-IN': bn,
  'ml-IN': ml,
  'kn-IN': kn,
  'mr-IN': mr,
  'gu-IN': gu,
} as const;

let media: MediaStub;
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

let origScrollIntoView: typeof HTMLElement.prototype.scrollIntoView;

function stubSelectDom() {
  origScrollIntoView = HTMLElement.prototype.scrollIntoView;
  HTMLElement.prototype.scrollIntoView = vi.fn();
  vi.stubGlobal('ResizeObserver', class {
    observe(): void {}
    unobserve(): void {}
    disconnect(): void {}
  });
}

function stubStorage() {
  storage.clear();
  vi.stubGlobal('localStorage', mockStorage);
  Object.defineProperty(window, 'localStorage', { value: mockStorage, configurable: true });
}

function stubViewport(narrow: boolean, systemDark = false) {
  media = { narrow, systemDark, narrowListeners: [], colorListeners: [] };
  vi.stubGlobal('matchMedia', (query: string) => {
    const isColorScheme = query.includes('prefers-color-scheme: dark');
    const listeners = isColorScheme ? media.colorListeners : media.narrowListeners;
    return {
      get matches() {
        return isColorScheme ? media.systemDark : media.narrow;
      },
      media: query,
      addEventListener: (_: string, listener: (event: { matches: boolean }) => void) => listeners.push(listener),
      removeEventListener: vi.fn(),
      addListener: vi.fn(),
      removeListener: vi.fn(),
    };
  });
}

function resize(narrow: boolean) {
  media.narrow = narrow;
  media.narrowListeners.forEach((listener) => listener({ matches: narrow }));
}

function findThemeAppProvider(): ValueProvider | undefined {
  return appConfig.providers.find(
    (provider): provider is ValueProvider =>
      typeof provider === 'object' && provider !== null && 'provide' in provider && provider.provide === IB_THEME_APP_ID,
  );
}

async function render(grantsOrOptions: string[] | RenderOptions = ['billing']) {
  const options: RenderOptions = Array.isArray(grantsOrOptions) ? { grants: grantsOrOptions } : grantsOrOptions;
  const capabilities = signal(options.grants ?? ['billing']);
  const state = signal<'authenticated' | 'unauthenticated'>(options.state ?? 'authenticated');
  const url = options.url ?? (state() === 'authenticated' ? '/' : '/auth/sign-in');
  const themeAppProvider = findThemeAppProvider();
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: LOCALE_DICTS,
      translocoConfig: {
        availableLangs: [...ADMIN_SUPPORTED_LANGUAGE_CODES],
        defaultLang: 'en-IN',
        reRenderOnLangChange: true,
      },
      preloadLangs: true,
    })],
    providers: [
      ...(themeAppProvider ? [themeAppProvider] : []),
      provideRouter([
        { path: '', component: OverviewStub },
        { path: 'attention/finance', component: FinanceStub },
        { path: 'auth/sign-in', component: SignInStub },
      ]),
      {
        provide: AdminSessionService,
        useValue: {
          state, capabilities, notice: signal('none'), signOutNotice: signal(null),
          adminId: signal('a1'), sessionId: signal('s1'), signOut: vi.fn(),
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(App);
  document.body.appendChild(fixture.nativeElement);
  await TestBed.inject(Router).navigateByUrl(url);
  await settle(fixture);
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities, state };
}

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

function key(target: Element, name: string, shiftKey = false) {
  target.dispatchEvent(new KeyboardEvent('keydown', { key: name, shiftKey, bubbles: true, cancelable: true }));
}

async function pickPalette(
  fixture: { detectChanges(): void; whenStable(): Promise<unknown> },
  combobox: HTMLButtonElement,
  optionLabel: string,
) {
  combobox.click();
  await settle(fixture);
  const options = Array.from(document.querySelectorAll<HTMLElement>('[role="listbox"] [role="option"]'));
  options.find((option) => option.textContent?.trim() === optionLabel)!.click();
  await settle(fixture);
}

async function assertLocalizedAppearanceLabels(
  fixture: { detectChanges(): void; whenStable(): Promise<unknown> },
  el: HTMLElement,
  expectedPaletteName: string,
) {
  const transloco = TestBed.inject(TranslocoService);
  for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
    transloco.setActiveLang(code);
    await settle(fixture);
    const shell = LOCALE_DICTS[code].console.shell;
    expect(el.querySelector('.adm-topbar button.ib-theme-trigger')?.getAttribute('aria-label')).toBe(shell.themeAppearance);
    const sidebarToggle = el.querySelector('aside.adm-sidebar--desktop ib-theme-toggle.is-inline')!;
    expect(sidebarToggle.querySelector('.ib-segmented')?.getAttribute('aria-label')).toBe(shell.themeLabel);
    expect(sidebarToggle.querySelector('[role="combobox"]')?.getAttribute('aria-label'))
      .toBe(`${shell.themePalette}: ${expectedPaletteName}`);
    const modeButtons = Array.from(sidebarToggle.querySelectorAll('.ib-segmented__item'))
      .map((button) => button.textContent?.trim());
    expect(modeButtons).toEqual([shell.themeLight, shell.themeDark, shell.themeSystem]);
  }
}

const sidebar = () => document.querySelector('aside.adm-sidebar') as HTMLElement | null;
const sheetDialog = () => document.querySelector('cdk-dialog-container[role="dialog"]') as HTMLElement | null;
const toggle = (el: HTMLElement) => el.querySelector('button.adm-menu-toggle') as HTMLButtonElement;
const langTrigger = (el: HTMLElement) => el.querySelector('button.adm-lang-trigger') as HTMLButtonElement;
const langPopover = () => document.querySelector('.adm-lang-popover') as HTMLElement | null;

beforeEach(() => {
  stubStorage();
  stubSelectDom();
  stubViewport(true);
});

afterEach(() => {
  TestBed.resetTestingModule();
  HTMLElement.prototype.scrollIntoView = origScrollIntoView;
  vi.unstubAllGlobals();
  storage.clear();
  document.body.innerHTML = '';
  document.documentElement.removeAttribute('data-theme');
  document.documentElement.removeAttribute('data-palette');
  document.documentElement.style.colorScheme = '';
  document.documentElement.lang = '';
});

describe('provider console navigation', () => {
  it('opens a Spartan BrnSheet drawer, restores focus on Escape, and focuses destination on navigation', async () => {
    const { fixture, el } = await render();
    expect(sidebar()).toBeNull();
    expect(toggle(el).getAttribute('aria-expanded')).toBe('false');

    toggle(el).focus();
    toggle(el).click();
    await settle(fixture);
    expect(sheetDialog()?.getAttribute('aria-modal')).toBe('true');
    expect(sidebar()).toBeTruthy();
    expect(sidebar()!.contains(document.activeElement)).toBe(true);
    expect(toggle(el).getAttribute('aria-expanded')).toBe('true');

    key(document.activeElement!, 'Escape');
    await settle(fixture);
    await settle(fixture);
    expect(sidebar()).toBeNull();
    expect(document.activeElement).toBe(toggle(el));
    expect(toggle(el).getAttribute('aria-expanded')).toBe('false');

    toggle(el).click();
    await settle(fixture);
    const finance = sidebar()!.querySelector('a[href="/attention/finance"]') as HTMLAnchorElement;
    expect(finance.textContent).toContain('Finance Attention');
    finance.click();
    await settle(fixture);
    await settle(fixture);
    expect(sidebar()).toBeNull();
    expect(document.activeElement?.textContent).toBe('Finance queue');
  });

  it('traps focus with CDK focus-trap anchors inside the open BrnSheet and closes via BrnSheetClose', async () => {
    const { fixture, el } = await render();
    toggle(el).focus();
    toggle(el).click();
    await settle(fixture);

    const dialog = sheetDialog();
    expect(dialog).toBeTruthy();
    const pane = dialog!.closest('.cdk-overlay-pane') as HTMLElement;
    expect(pane.querySelectorAll('.cdk-focus-trap-anchor').length).toBe(2);

    const closeBtn = sidebar()!.querySelector('button[brnSheetClose]') as HTMLButtonElement;
    expect(closeBtn).toBeTruthy();
    expect(document.activeElement).toBe(closeBtn);

    closeBtn.click();
    await settle(fixture);
    await settle(fixture);
    expect(sidebar()).toBeNull();
    expect(document.activeElement).toBe(toggle(el));
  });

  it('restores desktop navigation after a resize and closes the sheet', async () => {
    const { fixture, el } = await render();
    toggle(el).click();
    await settle(fixture);
    expect(sheetDialog()).toBeTruthy();

    resize(false);
    await settle(fixture);
    await settle(fixture);
    expect(sheetDialog()).toBeNull();
    expect(el.querySelector('aside.adm-sidebar--desktop')).toBeTruthy();
    expect(toggle(el).getAttribute('aria-expanded')).toBe('false');

    resize(true);
    await settle(fixture);
    expect(sidebar()).toBeNull();
  });

  it('switches language via Spartan BrnPopover with Escape and outside-click dismissal', async () => {
    const { fixture, el } = await render(['billing', 'support']);
    const trigger = langTrigger(el);
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(langPopover()).toBeNull();

    trigger.focus();
    trigger.click();
    await settle(fixture);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(langPopover()).toBeTruthy();

    key(document.body, 'Escape');
    await settle(fixture);
    await settle(fixture);
    expect(langPopover()).toBeNull();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');

    trigger.click();
    await settle(fixture);
    expect(langPopover()).toBeTruthy();
    document.body.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, cancelable: true }));
    document.body.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
    await settle(fixture);
    await settle(fixture);
    expect(langPopover()).toBeNull();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');

    trigger.click();
    await settle(fixture);
    const hindiOption = Array.from(langPopover()!.querySelectorAll<HTMLButtonElement>('button.adm-lang-option'))
      .find((btn) => btn.textContent?.includes('हिंदी'));
    expect(hindiOption).toBeTruthy();
    hindiOption!.click();
    await settle(fixture);
    await settle(fixture);
    expect(langPopover()).toBeNull();
    expect(document.documentElement.lang).toBe('hi-IN');
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
  });

  it('translates the shell and mirrors the active language to the document', async () => {
    stubViewport(false);
    const { fixture, el } = await render(['billing', 'support']);
    expect(document.documentElement.lang).toBe('en-IN');
    expect(toggle(el).getAttribute('aria-label')).toBe('Open navigation');

    TestBed.inject(TranslocoService).setActiveLang('hi-IN');
    await settle(fixture);
    expect(document.documentElement.lang).toBe('hi-IN');
    expect(toggle(el).getAttribute('aria-label')).toBe(hi.console.shell.openNavigation);
    expect(el.querySelector('.adm-sidebar__nav')?.textContent).toContain(hi.console.groups.commercial);
    expect(el.querySelector('.adm-sidebar__nav')?.textContent).toContain(hi.financeAttention.navLabel);
    expect(el.querySelector('.adm-sidebar__footer')?.textContent).toContain(hi.console.shell.sessionActive);
  });

  it('removes queue links when the grant is withdrawn', async () => {
    stubViewport(false);
    const { fixture, el, capabilities } = await render(['billing']);
    expect(el.querySelector('a[href="/attention/finance"]')).toBeTruthy();

    capabilities.set([]);
    await settle(fixture);
    expect(el.querySelector('a[href="/attention/finance"]')).toBeNull();
    expect(el.querySelector('a[href="/reports/money"]')).toBeNull();
  });

  it('opens sign-in in the saved mode and changes only the licensing palette', async () => {
    stubViewport(false);
    localStorage.setItem(IB_THEME_STORAGE_KEY, 'dark');

    const { fixture, el } = await render({ state: 'unauthenticated', grants: [], url: '/auth/sign-in' });
    expect(el.querySelector('.adm-auth-shell')).toBeTruthy();
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(document.documentElement.dataset['palette']).toBe('ib-default');

    const trigger = el.querySelector<HTMLButtonElement>('button[aria-label="Appearance"]');
    expect(trigger).toBeTruthy();
    trigger!.click();
    await settle(fixture);

    const dialog = document.querySelector<HTMLElement>('[role="dialog"][aria-label="Appearance"]');
    expect(dialog).toBeTruthy();
    const darkBtn = Array.from(dialog!.querySelectorAll<HTMLButtonElement>('[aria-label="Theme"] button'))
      .find((button) => button.textContent?.trim() === 'Dark');
    expect(darkBtn?.getAttribute('aria-pressed')).toBe('true');

    const combobox = dialog!.querySelector<HTMLButtonElement>('[role="combobox"]');
    expect(combobox?.getAttribute('aria-label')).toBe('Palette: IB-Default');
    combobox!.click();
    await settle(fixture);

    const options = Array.from(document.querySelectorAll<HTMLElement>('[role="listbox"] [role="option"]'));
    expect(options.map((option) => option.textContent?.trim())).toEqual([...CANONICAL_PALETTES]);
    options.find((option) => option.textContent?.trim() === 'Lagoon')!.click();
    await settle(fixture);

    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(document.documentElement.dataset['palette']).toBe('lagoon');
    expect(localStorage.getItem(IB_THEME_STORAGE_KEY)).toBe('dark');
    expect(localStorage.getItem(ibPaletteStorageKey('licensing'))).toBe('lagoon');
    expect(localStorage.getItem(ibPaletteStorageKey('merchant'))).toBeNull();

    TestBed.resetTestingModule();
    document.body.innerHTML = '';
    localStorage.setItem(ibPaletteStorageKey('licensing'), 'unknown-palette');
    localStorage.setItem(ibPaletteStorageKey('merchant'), 'cobalt');

    await render({ state: 'unauthenticated', grants: [], url: '/auth/sign-in' });
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(document.documentElement.dataset['palette']).toBe('ib-default');
    expect(localStorage.getItem(ibPaletteStorageKey('merchant'))).toBe('cobalt');
  });

  it('keeps console appearance controls and mode shortcuts in sync', async () => {
    stubViewport(false);
    const { fixture, el } = await render(['billing']);

    const desktopInline = el.querySelector<HTMLElement>('aside.adm-sidebar--desktop ib-theme-toggle.is-inline');
    expect(desktopInline).toBeTruthy();
    const inlineCombobox = desktopInline!.querySelector<HTMLButtonElement>('[role="combobox"]')!;
    expect(inlineCombobox.getAttribute('aria-label')).toBe('Palette: IB-Default');
    await pickPalette(fixture, inlineCombobox, 'Cobalt');
    expect(document.documentElement.dataset['palette']).toBe('cobalt');

    const compactTrigger = el.querySelector<HTMLButtonElement>('.adm-topbar button[aria-label="Appearance"]')!;
    compactTrigger.click();
    await settle(fixture);
    const dialog = document.querySelector<HTMLElement>('[role="dialog"][aria-label="Appearance"]')!;
    const dialogCombobox = dialog.querySelector<HTMLButtonElement>('[role="combobox"]')!;
    expect(dialogCombobox.getAttribute('aria-label')).toBe('Palette: Cobalt');
    await pickPalette(fixture, dialogCombobox, 'Lagoon');
    expect(inlineCombobox.getAttribute('aria-label')).toBe('Palette: Lagoon');
    key(document.body, 'Escape');
    await settle(fixture);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'M', altKey: true, shiftKey: true, bubbles: true, cancelable: true }));
    await settle(fixture);
    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(document.documentElement.dataset['palette']).toBe('lagoon');

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'M', altKey: true, shiftKey: true, bubbles: true, cancelable: true }));
    await settle(fixture);
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(document.documentElement.dataset['palette']).toBe('lagoon');

    const themeCmd = TestBed.inject(IbShortcutRegistryService).commands().find((cmd) => cmd.id === 'adm-cmd-theme');
    expect(themeCmd).toBeTruthy();
    themeCmd!.run();
    await settle(fixture);
    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(localStorage.getItem(IB_THEME_STORAGE_KEY)).toBe('system');
    expect(document.documentElement.dataset['palette']).toBe('lagoon');

    resize(true);
    await settle(fixture);
    toggle(el).click();
    await settle(fixture);
    const sheetInline = sidebar()!.querySelector<HTMLElement>('ib-theme-toggle.is-inline');
    expect(sheetInline?.querySelector<HTMLButtonElement>('[role="combobox"]')?.getAttribute('aria-label'))
      .toBe('Palette: Lagoon');
    key(document.activeElement!, 'Escape');
    await settle(fixture);
    resize(false);
    await settle(fixture);

    await assertLocalizedAppearanceLabels(fixture, el, 'Lagoon');
  });
});
