import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of } from 'rxjs';

import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { stubMemoryStorage } from '../billing.test-utils';
import { AccountCoverageComponent } from './account-coverage.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const accountId = '33333333-3333-4333-8333-333333333333';
const firstShop = '11111111-1111-4111-8111-111111111111';
const secondShop = '22222222-2222-4222-8222-222222222222';
const affiliations = `${API_BASE_URL}/billing/accounts/${accountId}/affiliations`;
const details = { shopName: 'Sunrise Stores', role: 'Owner', isDefault: false, lastUsedAt: null };

describe('Account coverage shop selection', () => {
  beforeEach(() => {
    stubMemoryStorage();
    TestBed.configureTestingModule({
      imports: [AccountCoverageComponent, TranslocoTestingModule.forRoot({
        langs: { 'en-IN': en }, translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
      })],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: AuthService, useValue: {} },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
        { provide: ShopContextService, useValue: { scope: signal({ userId: 'payer', shopId: '', epoch: 1 }) } },
        { provide: ActivatedRoute, useValue: {
          paramMap: of(convertToParamMap({ accountId })), queryParamMap: of(convertToParamMap({})),
        } },
      ],
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('selects the second eligible shop with the same name using its readable reference', () => {
    const fixture = TestBed.createComponent(AccountCoverageComponent);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(affiliations).flush({ accountId, accountName: 'Sunrise Group', requests: [], terms: [] });
    http.expectOne(API_BASE_URL + '/shops/me').flush([
      { ...details, shopId: firstShop, city: 'Bengaluru', shopReference: 'SHP-8M7P-K9V2' },
      { ...details, shopId: secondShop, city: 'Bengaluru', shopReference: 'SHP-7K3M-P9X2' },
      { ...details, shopId: accountId, role: 'Manager', shopReference: 'SHP-7K3M-PH4M' },
    ]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const shop = requiredValue(root.querySelector<HTMLSelectElement>('select#affiliation-shop'));
    expect(shop.options[1].textContent).toContain('SHP-8M7P-K9V2');
    expect(shop.options[2].textContent).toContain('SHP-7K3M-P9X2');
    expect([...shop.options].some(option => option.value === accountId)).toBe(false);

    shop.value = secondShop;
    shop.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const term = requiredValue(root.querySelector<HTMLSelectElement>('select#affiliation-term'));
    term.value = 'none';
    term.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    requiredValue(root.querySelector('form')).dispatchEvent(new Event('submit'));
    const request = http.expectOne({ method: 'POST', url: affiliations });
    expect(request.request.body.shopId).toBe(secondShop);
    expect(request.request.body.withoutCoverage).toBe(true);
    http.verify();
  });
});
