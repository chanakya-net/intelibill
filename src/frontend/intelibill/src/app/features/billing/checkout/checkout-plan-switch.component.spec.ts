import { TestBed } from '@angular/core/testing';
import { convertToParamMap } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { CheckoutDrafts } from './checkout-drafts';
import type { Quote } from './checkout.models';
import {
  cleanupCheckoutPage, id, order, ordersPath, path, render, reviewTime, scope, setupCheckoutPage, shopPage, shops,
  type CheckoutPageSetup,
} from './checkout-page.test-utils';

let http: CheckoutPageSetup['http'];
let query: CheckoutPageSetup['query'];
let quote: Quote;

beforeEach(async () => {
  ({ http, query, quote } = await setupCheckoutPage());
});

afterEach(cleanupCheckoutPage);

const termId = id(8);
const coveredShops = shops.map(shop => ({ ...shop, termId }));

function switchQuote(period: Quote['period'], newPricePaise: number): Quote {
  return {
    ...quote, period, startRule: 'PlanSwitch', termId, amountPaise: newPricePaise - 20000,
    previewEndsAt: period === 'Month' ? '2026-12-16T12:00:00Z' : '2027-11-16T12:00:00Z',
    planSwitch: {
      priorPricePaise: 30000, creditPaise: 20000, newPricePaise,
      priorStartsAt: '2026-11-06T12:00:00Z', priorEndsAt: '2026-12-06T12:00:00Z',
    },
  };
}

describe('Plan-switch checkout', () => {
  it.each([
    ['Month', 50000, '₹500.00', '₹300.00', en.billing.plans.monthly],
    ['Year', 500000, '₹5,000.00', '₹4,800.00', en.billing.plans.annual],
  ] as const)('shows the full %s price, unused credit, balance and new start before acceptance',
    async (period, newPricePaise, fullPrice, payable, periodLabel) => {
      const page = render();
      http.expectOne(path).flush(switchQuote(period, newPricePaise));
      await page.update();
      http.expectOne(path + '/shops').flush({ ...shopPage(shops), items: coveredShops });
      await page.update();
      expect(page.element('quote-period')?.textContent?.trim()).toBe(periodLabel);
      expect(page.element('full-price')?.textContent?.trim()).toBe(fullPrice);
      expect(page.element('unused-credit')?.textContent?.trim()).toBe('-₹200.00');
      expect(page.element('total')?.textContent?.trim()).toBe(payable);
      expect(page.element('start-rule')?.textContent).toContain('when the plan switch takes effect');
      expect(page.fixture.nativeElement.querySelector('[data-testid="renewal-preview"]')).toBeNull();
      expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);
    });

  it('releases the refused switch and offers renewal later when unused credit covers its price', async () => {
    query.next(convertToParamMap({ plan: quote.planVersionId, period: 'Year', auto: '1' }));
    const page = render();
    await page.update();
    http.expectOne(API_BASE_URL + '/billing/plans').flush({
      items: [{ versionId: quote.planVersionId, name: 'Annual plan', versionNumber: 1, includedShops: 2 }], nextCursor: null,
    });
    http.expectOne(ordersPath(scope.account) + '/eligible-shops').flush({
      accountId: scope.account, orderId: null, items: coveredShops, nextCursor: null,
    });
    await page.update();
    const create = await vi.waitFor(() => http.expectOne({ method: 'POST', url: ordersPath(scope.account) }));
    expect(create.request.body).toMatchObject({ planVersionId: quote.planVersionId, period: 'Year', termId: id(8) });
    create.flush({ code: 'Billing.CheckoutCreditCoversPrice' }, { status: 400, statusText: 'Bad Request' });
    await vi.waitFor(async () => {
      await page.update();
      expect(page.alert()).toContain('renew later without losing the remaining value');
    });
    expect(TestBed.inject(CheckoutDrafts).readCreate(scope)).toBeNull();
    expect(page.button(en.billing.checkout.retry)).toBeUndefined();
    expect(page.button(en.billing.checkout.create)?.disabled).toBe(false);
  });

  it('shows that a verified plan switch awaits its effective start', async () => {
    const page = render();
    const review: Quote = {
      ...switchQuote('Month', 50000),
      acceptance: { operationKey: id(9), snapshotHash: quote.snapshotHash, acceptedAt: reviewTime },
    };
    http.expectOne(path).flush(review);
    await page.update();
    http.expectOne(path + '/shops').flush({ ...shopPage(shops), items: coveredShops });
    http.expectOne(path + '/payment').flush({
      schemaVersion: 1, accountId: scope.account, orderId: order, attemptId: id(6), payment: 'Verified', fulfilment: 'Pending',
      access: 'NotApplicable', amountPaise: review.amountPaise, currency: 'INR', startedAt: reviewTime, verifiedAt: reviewTime,
      termId: null, termStartsAt: null, termEndsAt: null, shopsTotal: shops.length, shopsApplied: 0, canStart: false, launch: null,
    });
    const root: HTMLElement = page.fixture.nativeElement;
    await vi.waitFor(async () => {
      await page.update();
      const notice = root.querySelector('[data-testid="plan-switch-pending"]');
      expect(notice?.textContent?.trim()).toBe(en.billing.checkout.payment.switchPending);
    });
    expect(root.querySelector('[data-testid="capacity-pending"]')).toBeNull();
    expect(root.querySelector('[data-testid="payment-term"]')).toBeNull();
  });
});
