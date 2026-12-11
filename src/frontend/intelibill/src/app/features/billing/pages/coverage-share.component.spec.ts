import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';

import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { billingRoutes } from '../billing.routes';
import { CoverageShareComponent } from './coverage-share.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const accountId = '33333333-3333-4333-8333-333333333333';
const shopId = '11111111-1111-4111-8111-111111111111';

describe('Shared coverage', () => {
  it('passes the selected payer account and the shared shop into the existing consent request', async () => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot({
        langs: { 'en-IN': en }, translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
      })],
      providers: [
        provideRouter([{ path: 'billing', children: [{
          ...billingRoutes.find(route => route.path === 'share/shop/:targetId'),
          loadComponent: undefined,
          component: CoverageShareComponent,
        }] }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: {} },
        { provide: ShopContextService, useValue: { scope: signal({ userId: 'user-a', shopId: '', epoch: 1 }) } },
      ],
    });

    const harness = await RouterTestingHarness.create(`/billing/share/shop/${shopId}`);
    const root = requiredValue(harness.routeNativeElement);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${API_BASE_URL}/billing/accounts`).flush({
      accounts: [{
        accountId, name: 'Sunrise', reference: 'ACC-8M7P-K9V2', role: 'Owner',
        createdAt: '2026-11-30T10:00:00Z',
      }],
    });
    http.expectOne(`${API_BASE_URL}/shops/me`).flush([]);
    harness.detectChanges();

    const accounts = requiredValue(root.querySelector<HTMLSelectElement>('select'));
    expect(accounts.options[1].textContent).toContain('Sunrise · ACC-8M7P-K9V2');
    accounts.value = accountId;
    accounts.dispatchEvent(new Event('change'));
    harness.detectChanges();

    expect(root.textContent).not.toContain(shopId);
    expect(root.querySelector('[data-testid="continue-shared-coverage"]')?.getAttribute('href'))
      .toBe(`/billing/accounts/${accountId}/coverage?sharedShop=${shopId}`);
    http.verify();
  }, 20_000);
});
