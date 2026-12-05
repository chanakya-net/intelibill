import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SESSION_PORT, type SessionState } from '@intelibill/api';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { of } from 'rxjs';
import en from '../assets/i18n/en-IN.json';
import ta from '../assets/i18n/ta-IN.json';
import { describe, expect, it, vi } from 'vitest';
import { AdminSessionService, type SessionNotice } from './features/auth/admin-session.service';
import { LandingPageComponent } from './landing-page.component';

function render(notice: SessionNotice = 'none', grants: string[] = ['admin.invitations.manage']) {
  const state = signal<SessionState>('authenticated');
  const reason = signal<SessionNotice>(notice);
  const check = vi.fn(() => of('active' as const));
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: { 'en-IN': en, 'ta-IN': ta },
      translocoConfig: { availableLangs: ['en-IN', 'ta-IN'], defaultLang: 'en-IN', reRenderOnLangChange: true },
      preloadLangs: true,
    })],
    providers: [
      provideRouter([]),
      { provide: SESSION_PORT, useValue: { state, capabilities: signal(grants) } },
      { provide: AdminSessionService, useValue: { notice: reason, check } },
    ],
  });
  const view = TestBed.createComponent(LandingPageComponent);
  view.detectChanges();
  return { state, reason, check, view, page: view.nativeElement as HTMLElement };
}

describe('provider console landing', () => {
  it('clears grants after the session ends without consulting browser storage', () => {
    const readStorage = vi.spyOn(Storage.prototype, 'getItem');
    try {
      const { state, reason, view, page } = render();
      expect(page.querySelector('a[href="/admin-users/invite"]')).toBeTruthy();
      state.set('unauthenticated');
      reason.set('ended');
      view.detectChanges();
      expect(page.querySelector('a[href="/admin-users/invite"]')).toBeNull();
      expect(page.querySelector('[role="alert"]')?.textContent).toContain('Your provider session ended.');
      expect(page.querySelector('a[href="/auth/sign-in"]')).toBeTruthy();
      expect(readStorage).not.toHaveBeenCalled();
    } finally {
      readStorage.mockRestore();
    }
  });

  it('offers to continue after the access token lapses instead of signing out', () => {
    const { state, reason, check, view, page } = render();
    state.set('unauthenticated');
    reason.set('expired');
    view.detectChanges();
    expect(page.querySelector('a[href="/admin-users/invite"]')).toBeNull();
    expect(page.textContent).toContain('Your provider access paused.');
    page.querySelector<HTMLButtonElement>('button')!.click();
    expect(check).toHaveBeenCalledOnce();
  });

  it('hides grants and offers only a manual retry when renewal is unconfirmed', () => {
    const { state, reason, check, view, page } = render();
    state.set('unauthenticated');
    reason.set('uncertain');
    view.detectChanges();
    expect(page.querySelector('a[href="/admin-users/invite"]')).toBeNull();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('could not confirm your provider session');
    expect(page.querySelector('a[href="/auth/sign-in"]')).toBeNull();
    expect(check).not.toHaveBeenCalled();
    page.querySelector<HTMLButtonElement>('button')!.click();
    expect(check).toHaveBeenCalledOnce();
  });

  it('links the catalogue drafts only for the Licensing Manager grant', () => {
    const { page } = render('none', ['licensing-manager']);
    expect(page.querySelector('a[href="/catalogue"]')?.textContent).toContain('Plan catalogue drafts');
    TestBed.resetTestingModule();
    const other = render('none', ['support', 'platform-owner']);
    expect(other.page.querySelector('a[href="/catalogue"]')).toBeNull();
  });

  it('links device permissions on /accounts for Security Administrator alone without offering commercial status', () => {
    const security = render('none', ['security-administrator']);
    const link = security.page.querySelector('a[href="/accounts"]');
    expect(link?.textContent).toContain('Device permissions');
    expect(security.page.textContent).not.toContain('Account access status');
    TestBed.resetTestingModule();
    const platform = render('none', ['platform-owner']);
    expect(platform.page.querySelector('a[href="/accounts"]')).toBeNull();
    TestBed.resetTestingModule();
    const support = render('none', ['support']);
    expect(support.page.querySelector('a[href="/accounts"]')?.textContent).toContain('Account access status');
  });

  it('renders a calm 2-pane split home with capped start-here rows, tabbed area exploration, and Alt+Shift shortcuts', () => {
    const { view, page } = render('none', [
      'billing',
      'support',
      'licensing-manager',
      'shop-registrations.read',
      'admin.access.manage',
      'admin.audit.identity.read',
    ]);
    const startHereRows = page.querySelectorAll('section[aria-labelledby="start-here-heading"] .landing-row');
    expect(startHereRows.length).toBe(6);

    const tabs = Array.from(page.querySelectorAll<HTMLButtonElement>('[role="tab"]'));
    expect(tabs.length).toBe(4);
    expect(page.querySelector('.landing-right-pane a[href="/accounts"]')).toBeTruthy();

    tabs[1]!.click();
    view.detectChanges();
    expect(page.querySelector('.landing-right-pane a[href="/payments/documents"]')).toBeTruthy();
    expect(page.querySelector('.landing-right-pane a[href="/payments/refunds"]')).toBeTruthy();
    expect(page.querySelector('.landing-right-pane a[href="/catalogue"]')).toBeTruthy();

    tabs[2]!.click();
    view.detectChanges();
    expect(page.querySelector('.landing-right-pane a[href="/audit"]')).toBeTruthy();
    expect(page.querySelector('.landing-right-pane a[href="/admin-users"]')).toBeTruthy();

    tabs[3]!.click();
    view.detectChanges();
    expect(page.querySelectorAll('.landing-grant-chip').length).toBe(6);
    expect(page.querySelector('.landing-right-pane a[href="/security/sessions"]')).toBeTruthy();

    const kbds = Array.from(page.querySelectorAll('ib-kbd')).map((el) =>
      Array.from(el.querySelectorAll('kbd'))
        .map((part) => part.textContent?.trim())
        .join('+'),
    );
    expect(kbds).toContain('Alt+Shift+A');
    expect(kbds).toContain('Alt+Shift+P');
    expect(kbds).not.toContain('Alt+A');
    expect(kbds).not.toContain('Alt+P');
  });

  it('translates the overview when the console language changes', () => {
    const { view, page } = render('none', ['billing', 'support']);

    TestBed.inject(TranslocoService).setActiveLang('ta-IN');
    view.detectChanges();
    expect(TestBed.inject(TranslocoService).getActiveLang()).toBe('ta-IN');
    expect(page.querySelector('h1')?.textContent?.trim()).toBe(ta.console.shell.eyebrow);
    expect(page.textContent).toContain(ta.console.shell.grantCount.replace('{{count}}', '2'));
  });
});
