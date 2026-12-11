import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { BehaviorSubject } from 'rxjs';
import { vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { stubMemoryStorage } from '../billing.test-utils';
import { CheckoutPageComponent } from './checkout-page.component';
import { shopSetHash, type Quote } from './checkout.models';

export const id = (value: number) => '00000000-0000-4000-8000-00000000000' + value;
const owner = { userId: id(1), shopId: id(2) };
export const scope = { ...owner, account: id(3) };
export const order = id(4);
export const ordersPath = (account: string) => `${API_BASE_URL}/billing/accounts/${account}/orders`;
export const pathFor = (account: string, orderId: string) => `${ordersPath(account)}/${orderId}`;
export const path = pathFor(scope.account, order);
export const shops = [
  { shopId: id(5), name: 'Market Road', termId: null },
  { shopId: id(6), name: 'Station Road', termId: null },
];
export const reviewTime = '2026-11-16T12:00:00Z';
export const shopPage = (items: typeof shops, nextCursor: string | null = null) => ({
  accountId: scope.account, orderId: order, items, nextCursor,
});

export type CheckoutPageSetup = Awaited<ReturnType<typeof setupCheckoutPage>>;

export async function setupCheckoutPage() {
  stubMemoryStorage();
  vi.stubGlobal('navigator', { locks: { request: async (_: string, run: () => unknown) => run() } });
  vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
  vi.setSystemTime(new Date(reviewTime));
  const params = new BehaviorSubject(convertToParamMap({ accountId: scope.account }));
  const query = new BehaviorSubject(convertToParamMap({ order }));
  const quote: Quote = {
    accountId: scope.account, orderId: order, reference: 'ORD-8M7P-K9V2', revision: 1, schemaVersion: 1,
    planVersionId: id(7), planName: 'Multi-shop', planVersion: 2, period: 'Month',
    termId: null, amountPaise: 27005, currency: 'INR', priceBasis: 'TaxInclusiveFinal',
    capacity: 3, membersPerShop: 8, shopCount: shops.length, shopHash: await shopSetHash(shops.map(shop => shop.shopId)),
    snapshotHash: 'a'.repeat(64), customerTermsVersion: 'terms/3', refundPolicyVersion: 'refund/2',
    billingTimeZone: 'Asia/Kolkata', previewStartsAt: reviewTime, previewEndsAt: '2026-12-16T12:00:00Z',
    expiresAt: '2026-11-16T12:15:00Z', startRule: 'Fulfilment', graceDaysIncluded: 0, developmentFixture: false,
    acceptance: null,
  };
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({
      langs: { 'en-IN': en }, translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' }, preloadLangs: true,
    })],
    providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: ActivatedRoute, useValue: { paramMap: params, queryParamMap: query } },
      { provide: ShopContextService, useValue: { scope: signal(owner) } },
      { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
    ],
  });
  return { params, query, quote, http: TestBed.inject(HttpTestingController) };
}

export function cleanupCheckoutPage() {
  try {
    TestBed.inject(HttpTestingController).verify();
  } finally {
    TestBed.resetTestingModule();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  }
}

export function render() {
  const fixture = TestBed.createComponent(CheckoutPageComponent);
  fixture.detectChanges();
  const root = fixture.nativeElement as HTMLElement;
  return {
    fixture,
    element: (id: string) => root.querySelector<HTMLElement>(`[data-testid="checkout-${id}"]`),
    covered: () => Array.from(root.querySelectorAll('[data-testid="checkout-covered-shop"] span'), item => item.textContent),
    // This fixture requires a consent checkbox in the rendered checkout.
    // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
    consent: () => root.querySelector<HTMLInputElement>('input[type="checkbox"]')!,
    button: (label: string) => Array.from(root.querySelectorAll('button')).find(button => button.textContent?.trim() === label),
    alert: () => root.querySelector('[role="alert"]')?.textContent,
    update: async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    },
  };
}
