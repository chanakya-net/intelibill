import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SESSION_PORT, type SessionState } from '@intelibill/api';
import { TranslocoService, TranslocoTestingModule } from '@ngneat/transloco';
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

  it('offers the console language and the granted attention queues from the overview', () => {
    const { view, page } = render('none', ['billing', 'support']);
    const links = Array.from(page.querySelectorAll('[data-testid="landing-attention"] a')).map(a => a.getAttribute('href'));
    expect(links).toEqual(['/attention/access', '/attention/finance', '/reports/money']);

    const select = page.querySelector<HTMLSelectElement>('[data-testid="console-language"]')!;
    select.value = 'ta-IN';
    select.dispatchEvent(new Event('change'));
    view.detectChanges();
    expect(TestBed.inject(TranslocoService).getActiveLang()).toBe('ta-IN');
    expect(page.querySelector('h1')?.textContent).toBe(ta.console.shell.eyebrow);
    expect(page.textContent).toContain(ta.financeAttention.navLabel);
    expect(page.textContent).toContain(ta.console.shell.grantCount.replace('{{count}}', '2'));
  });

  it('shows no attention queue without a reading grant', () => {
    const { page } = render('none', ['admin.audit.identity.read']);
    expect(page.querySelector('[data-testid="landing-attention"]')).toBeNull();
  });
});
