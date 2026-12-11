import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { AuthService } from '../../../core/auth/auth.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { ClosureApi } from './closure-api.service';
import { OwnerReopeningComponent } from './owner-reopening.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

describe('owner-issued reopening consent', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('requires explicit selection, retries with the same operation, and clears the receipt on a shop change', async () => {
    const session = signal({
      activeShopId: 'shop', user: { id: 'owner', firstName: 'Lake', lastName: 'Owner' }, shops: [{ shopId: 'shop', role: 'Owner' }],
    });
    const reopeningCandidates = vi.fn(async () => [{
      closureId: 'closure', scope: 'Shop', closedAt: '2026-11-30T03:00:00Z', shopName: 'Lake Shop',
    }]);
    const requestReopening = vi.fn().mockRejectedValueOnce(new Error('Lost response')).mockResolvedValue({ reference: 'CNS-EXAMPLE' });
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot({
        langs: { 'en-IN': en }, translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' }, preloadLangs: true,
      })],
      providers: [
        { provide: AuthService, useValue: { session } },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
        { provide: ClosureApi, useValue: { reopeningCandidates, requestReopening } },
      ],
    });
    const fixture = TestBed.createComponent(OwnerReopeningComponent);
    fixture.componentRef.setInput('shop', 'shop');
    fixture.detectChanges();
    const page: HTMLElement = fixture.nativeElement;
    const click = async (label: string) => {
      const button = [...page.querySelectorAll('button')].find(item => item.textContent.trim() === label);
      requiredValue(button).click();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    await click('Request reopening');
    expect(page.textContent).toContain('Lake Shop');
    expect(page.textContent).toContain('Lake Owner');
    expect(requestReopening).not.toHaveBeenCalled();
    await click('Owner consent to reopen');
    await click('Owner consent to reopen');
    const key = requestReopening.mock.calls[0][2];
    expect(requestReopening.mock.calls).toEqual([
      ['shop', 'closure', key, 'Lake Owner'], ['shop', 'closure', key, 'Lake Owner'],
    ]);
    expect(page.textContent).toContain('CNS-EXAMPLE');
    session.update(value => ({ ...value, activeShopId: 'another-shop' }));
    fixture.detectChanges();
    expect(page.textContent).not.toContain('CNS-EXAMPLE');
  });
});
