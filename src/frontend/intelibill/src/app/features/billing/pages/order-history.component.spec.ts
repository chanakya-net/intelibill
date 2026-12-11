import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { billingRoutes } from '../billing.routes';
import { OrderHistoryComponent } from './order-history.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const accountId = '33333333-3333-4333-8333-333333333333';
const firstId = '11111111-1111-4111-8111-111111111111';
const secondId = '22222222-2222-4222-8222-222222222222';
const orders = `/billing/accounts/${accountId}/orders`;
const lookup = `${API_BASE_URL}/billing/accounts/${accountId}/lookups/orders`;
const order = {
  id: firstId, name: 'Growth', reference: 'ORD-8M7P-K9V2', amountPaise: 1200000,
  currency: 'INR', createdAt: '2026-11-30T10:00:00Z', state: 'Accepted',
};

describe('Merchant order history', () => {
  it('shows a later equal-value order and opens the checkout identified by the selected row', async () => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot({
        langs: { 'en-IN': en }, translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
      })],
      providers: [
        provideRouter([{ path: 'billing', children: [{
          path: billingRoutes.find(route => route.path === 'accounts/:accountId/orders')?.path,
          component: OrderHistoryComponent,
        }] }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ShopContextService, useValue: { scope: signal({ userId: 'user-a', shopId: '', epoch: 1 }) } },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
      ],
    });
    const harness = await RouterTestingHarness.create(orders);
    const root = requiredValue(harness.routeNativeElement);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${API_BASE_URL}/billing/accounts`).flush({
      accounts: [{
        accountId, name: 'Sunrise', reference: 'ACC-8M7P-K9V2', role: 'Owner', createdAt: order.createdAt,
      }],
    });
    harness.detectChanges();
    requiredValue(root.querySelector<HTMLButtonElement>('ib-record-picker button')).click();
    const first = http.expectOne({ method: 'POST', url: lookup });
    expect(first.request.body).toEqual({ query: '', after: null });
    first.flush({ items: [order], nextCursor: 'next' });
    await Promise.resolve();
    harness.detectChanges();
    const panel = () => requiredValue(document.querySelector<HTMLElement>('.ib-record-picker__panel'));
    expect(panel().textContent).toContain('ORD-8M7P-K9V2');
    expect(panel().textContent).toContain('₹12,000');

    requiredValue([...panel().querySelectorAll('button')].find(button => button.textContent?.trim() === 'Load more')).click();
    const second = http.expectOne({ method: 'POST', url: lookup });
    expect(second.request.body).toEqual({ query: '', after: 'next' });
    second.flush({ items: [{ ...order, id: secondId, reference: 'ORD-7K3M-P9X2' }], nextCursor: null });
    await Promise.resolve();
    harness.detectChanges();
    const choice = [...panel().querySelectorAll<HTMLButtonElement>('button[role="option"]')]
      .find(row => row.textContent?.includes('ORD-7K3M-P9X2'));
    requiredValue(choice).click();
    harness.detectChanges();
    expect(root.querySelector('[data-testid="billing-open-order"]')?.getAttribute('href'))
      .toBe(`/billing/accounts/${accountId}/checkout?order=${secondId}`);
    harness.fixture.destroy();
    http.verify();
  }, 20_000);
});
