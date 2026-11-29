import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../assets/i18n/en-IN.json';
import hi from '../assets/i18n/hi-IN.json';
import { App } from './app';
import { AdminSessionService } from './features/auth/admin-session.service';

@Component({
  template: '<h1 class="ib-page-title">Overview page</h1>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class OverviewStub {}

@Component({
  template: '<h1 class="ib-page-title">Finance queue</h1>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class FinanceStub {}

interface MediaStub {
  matches: boolean;
  listeners: ((event: { matches: boolean }) => void)[];
}

let media: MediaStub;

function stubViewport(narrow: boolean) {
  media = { matches: narrow, listeners: [] };
  vi.stubGlobal('matchMedia', (query: string) => ({
    get matches() { return media.matches; },
    media: query,
    addEventListener: (_: string, listener: (event: { matches: boolean }) => void) => media.listeners.push(listener),
    removeEventListener: vi.fn(),
    addListener: vi.fn(),
    removeListener: vi.fn(),
  }));
}

function resize(narrow: boolean) {
  media.matches = narrow;
  media.listeners.forEach(listener => listener({ matches: narrow }));
}

async function render(grants: string[] = ['billing']) {
  const capabilities = signal(grants);
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: { 'en-IN': en, 'hi-IN': hi },
      translocoConfig: { availableLangs: ['en-IN', 'hi-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
      preloadLangs: true,
    })],
    providers: [
      provideRouter([
        { path: '', component: OverviewStub },
        { path: 'attention/finance', component: FinanceStub },
      ]),
      {
        provide: AdminSessionService,
        useValue: {
          state: signal('authenticated'), capabilities, notice: signal('none'), signOutNotice: signal(null),
          adminId: signal('a1'), sessionId: signal('s1'), signOut: vi.fn(),
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(App);
  document.body.appendChild(fixture.nativeElement);
  await TestBed.inject(Router).navigateByUrl('/');
  await settle(fixture);
  return { fixture, el: fixture.nativeElement as HTMLElement, capabilities };
}

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

function key(target: Element, name: string, shiftKey = false) {
  target.dispatchEvent(new KeyboardEvent('keydown', { key: name, shiftKey, bubbles: true, cancelable: true }));
}

const sidebar = (el: HTMLElement) => el.querySelector('aside.adm-sidebar') as HTMLElement;
const toggle = (el: HTMLElement) => el.querySelector('button.adm-menu-toggle') as HTMLButtonElement;

beforeEach(() => stubViewport(true));

afterEach(() => {
  TestBed.resetTestingModule();
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

describe('provider console navigation', () => {
  it('keyboard dismissal restores the opener and navigation focuses the new route', async () => {
    const { fixture, el } = await render();
    expect(sidebar(el).hasAttribute('inert')).toBe(true);

    toggle(el).focus();
    toggle(el).click();
    await settle(fixture);
    expect(sidebar(el).hasAttribute('inert')).toBe(false);
    expect(sidebar(el).getAttribute('aria-modal')).toBe('true');
    expect(sidebar(el).contains(document.activeElement)).toBe(true);

    key(document.activeElement!, 'Escape');
    await settle(fixture);
    expect(sidebar(el).hasAttribute('inert')).toBe(true);
    expect(document.activeElement).toBe(toggle(el));
    expect(toggle(el).getAttribute('aria-expanded')).toBe('false');

    toggle(el).click();
    await settle(fixture);
    const finance = sidebar(el).querySelector('a[href="/attention/finance"]') as HTMLAnchorElement;
    expect(finance.textContent).toContain('Finance Attention');
    finance.click();
    await settle(fixture);
    await settle(fixture);
    expect(sidebar(el).hasAttribute('inert')).toBe(true);
    expect(document.activeElement?.textContent).toBe('Finance queue');
  });

  it('keeps Tab and Shift+Tab inside the open drawer', async () => {
    const { fixture, el } = await render();
    toggle(el).click();
    await settle(fixture);
    const focusable = Array.from(sidebar(el).querySelectorAll<HTMLElement>('a[href], button'));
    const [first, last] = [focusable[0], focusable[focusable.length - 1]];

    last.focus();
    key(last, 'Tab');
    expect(document.activeElement).toBe(first);
    key(first, 'Tab', true);
    expect(document.activeElement).toBe(last);
  });

  it('restores desktop navigation after a resize and closes the drawer', async () => {
    const { fixture, el } = await render();
    toggle(el).click();
    await settle(fixture);

    resize(false);
    await settle(fixture);
    expect(sidebar(el).hasAttribute('inert')).toBe(false);
    expect(sidebar(el).hasAttribute('aria-modal')).toBe(false);
    expect(toggle(el).getAttribute('aria-expanded')).toBe('false');

    resize(true);
    await settle(fixture);
    expect(sidebar(el).hasAttribute('inert')).toBe(true);
  });

  it('translates the shell and mirrors the active language to the document', async () => {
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
    const { fixture, el, capabilities } = await render(['billing']);
    expect(el.querySelector('a[href="/attention/finance"]')).toBeTruthy();

    capabilities.set([]);
    await settle(fixture);
    expect(el.querySelector('a[href="/attention/finance"]')).toBeNull();
    expect(el.querySelector('a[href="/reports/money"]')).toBeNull();
  });
});
