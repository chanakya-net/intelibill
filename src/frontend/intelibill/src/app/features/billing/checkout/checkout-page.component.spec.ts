import { TestBed } from '@angular/core/testing';
import { convertToParamMap } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { CheckoutDrafts } from './checkout-drafts';
import { shopSetHash, type AcceptQuote, type Quote } from './checkout.models';
import { CheckoutService } from './checkout.service';
import {
  cleanupCheckoutPage, id, order, ordersPath, path, pathFor, render, reviewTime, scope, setupCheckoutPage, shopPage, shops,
  type CheckoutPageSetup,
} from './checkout-page.test-utils';
import { requiredValue } from '../../../../../tests/helpers/required-value';

let http: CheckoutPageSetup['http'];
let params: CheckoutPageSetup['params'];
let query: CheckoutPageSetup['query'];
let quote: Quote;

beforeEach(async () => {
  ({ http, params, query, quote } = await setupCheckoutPage());
});

afterEach(cleanupCheckoutPage);

const acceptPath = path + '/accept';
const notStarted = () => ({
  schemaVersion: 1, accountId: scope.account, orderId: order, attemptId: null, payment: 'NotStarted',
  fulfilment: 'NotFulfilled', access: 'NotApplicable', amountPaise: 27005, currency: 'INR', startedAt: null,
  verifiedAt: null, termId: null, termStartsAt: null, termEndsAt: null, shopsTotal: 2, shopsApplied: 0,
  canStart: false, launch: null,
});

async function load(page: ReturnType<typeof render>) {
  http.expectOne(path).flush(quote);
  await page.update();
}

async function showCoverage(page: ReturnType<typeof render>) {
  http.expectOne(path + '/shops').flush(shopPage(shops));
  await vi.waitFor(async () => {
    await page.update();
    expect(page.covered()).toEqual(shops.map(shop => shop.name));
  });
}

async function submit(page: ReturnType<typeof render>) {
  page.consent().click();
  await page.update();
  requiredValue(page.button(en.billing.checkout.accept)).click();
  await page.update();
  return http.expectOne({ method: 'POST', url: acceptPath });
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CheckoutPageComponent', () => {
  it('discloses forfeited trial time before the payment is accepted', async () => {
    quote = { ...quote, freshStart: { policy: 'paid-fresh-start/1', trialShopCount: 1, trialSourceHash: 'a'.repeat(64) } };
    const page = render();
    await load(page);
    await showCoverage(page);
    expect(page.element('trial-forfeiture')?.textContent).toContain(en.billing.checkout.trialForfeiture);
    expect(page.element('restricted-gap')).toBeNull();
    expect(page.element('preview-dates')?.textContent).toContain('16 Dec 2026');
  });

  it('shows frozen quote facts and requires every shop page plus explicit confirmation', async () => {
    const page = render();
    await load(page);
    const first = http.expectOne(path + '/shops');
    expect(page.element('total')?.textContent).toBe('₹270.05');
    expect(page.element('unused-credit')).toBeNull();
    expect(page.element('full-price')).toBeNull();
    expect(page.element('quote-period')?.textContent?.trim()).toBe(en.billing.plans.monthly);
    expect(page.element('reference')?.textContent?.trim()).toBe('ORD-8M7P-K9V2');
    expect(page.element('capacity')?.textContent).toBe('3');
    expect(page.element('member-limit')?.textContent).toBe('8');
    expect(Array.from(requiredValue(page.element('policies')).querySelectorAll('dd'), item => item.textContent)).toEqual(
      ['terms/3', 'refund/2']
    );
    expect(page.consent().disabled).toBe(true);
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);

    const cursor = shops[0].shopId;
    first.flush(shopPage(shops.slice(0, 1), cursor));
    await page.update();
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);
    http.expectOne(path + '/shops?after=' + cursor).flush(shopPage(shops.slice(1)));
    await vi.waitFor(async () => {
      await page.update();
      expect(page.covered()).toEqual(shops.map(shop => shop.name));
    });

    expect(page.consent().disabled).toBe(false);
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);
    page.consent().click();
    await page.update();
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(false);
    http.expectNone(acceptPath);
  });

  it('disables acceptance at the expiry instant', async () => {
    vi.setSystemTime(Date.parse(quote.expiresAt) - 1000);
    const page = render();
    await load(page);
    await showCoverage(page);
    page.consent().click();
    await page.update();
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(false);
    await vi.advanceTimersByTimeAsync(1000);
    await page.update();
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);
    expect(page.alert()).toContain(en.billing.checkout.errors.expired);
    http.expectNone(acceptPath);
  });

  it('locks the review when the server reports expiry ahead of the device clock', async () => {
    const page = render();
    await load(page);
    await showCoverage(page);
    const request = await submit(page);
    request.flush({ code: 'Billing.CheckoutExpired' }, { status: 409, statusText: 'Conflict' });
    await vi.waitFor(async () => {
      await page.update();
      expect(page.alert()).toContain(en.billing.checkout.errors.expired);
    });
    expect(page.consent().disabled).toBe(true);
    expect(page.button(en.billing.checkout.accept)?.disabled).toBe(true);
    expect(TestBed.inject(CheckoutDrafts).readAccept(scope, order)).toBeNull();
  });

  it('retains a lost acceptance across remount and retries the same body after lookup returns 404', async () => {
    const page = render();
    await load(page);
    await showCoverage(page);
    const request = await submit(page);
    const command = request.request.body as AcceptQuote;
    expect(command).toEqual({
      operationKey: expect.any(String), expectedRevision: quote.revision, snapshotHash: quote.snapshotHash,
      customerTermsVersion: quote.customerTermsVersion, refundPolicyVersion: quote.refundPolicyVersion, confirmed: true,
    });
    const drafts = TestBed.inject(CheckoutDrafts);
    expect(drafts.readAccept(scope, order)).toEqual({ command, settled: false });
    request.error(new ProgressEvent('error'));
    await page.update();
    expect(page.alert()).toContain(en.billing.checkout.errors.unknown);
    page.fixture.destroy();

    const reopened = render();
    http.expectOne(ordersPath(scope.account) + '/operations/accept/' + command.operationKey)
      .flush(null, { status: 404, statusText: 'Not Found' });
    await reopened.update();
    await load(reopened);
    await showCoverage(reopened);
    expect(drafts.readAccept(scope, order)).toEqual({ command, settled: false });
    expect(reopened.button(en.billing.checkout.accept)).toBeUndefined();
    http.expectNone(acceptPath);

    requiredValue(reopened.button(en.billing.checkout.retry)).click();
    await reopened.update();
    const retry = http.expectOne({ method: 'POST', url: acceptPath });
    expect(retry.request.body).toEqual(command);
    retry.flush({ ...quote, acceptance: { operationKey: command.operationKey, snapshotHash: quote.snapshotHash, acceptedAt: reviewTime } });
    await vi.waitFor(async () => {
      await reopened.update();
      expect(reopened.element('accepted')).toBeTruthy();
    });
    await showCoverage(reopened);
    http.expectOne(path + '/payment').flush(notStarted());
    expect(drafts.readAccept(scope, order)).toEqual({ command, settled: true });
  });

  it('ignores a quote response after navigation changes the billing account', async () => {
    const page = render();
    const previous = http.expectOne(path);
    const otherAccount = id(8);
    const otherOrder = id(9);
    params.next(convertToParamMap({ accountId: otherAccount }));
    query.next(convertToParamMap({ order: otherOrder }));
    await page.update();
    const current = http.expectOne(pathFor(otherAccount, otherOrder));
    previous.flush(quote);
    await page.update();
    expect(page.element('total')).toBeNull();
    http.expectNone(path + '/shops');

    const otherQuote = { ...quote, accountId: otherAccount, orderId: otherOrder, amountPaise: 45000 };
    current.flush(otherQuote);
    await page.update();
    http.expectOne(pathFor(otherAccount, otherOrder) + '/shops')
      .flush({ ...shopPage(shops), accountId: otherAccount, orderId: otherOrder });
    await page.update();
    expect(page.element('total')?.textContent).toBe('₹450.00');
  });

  it('replaces an accepted unpaid monthly draft when arriving from the hub with period=Year&auto=1', async () => {
    const singleShop = { shopId: id(5), name: 'Market Road', termId: null };
    const singleHash = await shopSetHash([singleShop.shopId]);
    const acceptedMonthly: Quote = acceptedMonthlyQuote(singleHash);
    const drafts = TestBed.inject(CheckoutDrafts);
    await drafts.prepareCreate(scope, {
      operationKey: id(9),
      planVersionId: quote.planVersionId,
      period: 'Month',
      shopIds: [singleShop.shopId],
      extraShops: 0,
      expectedRevision: 1,
      termId: null,
    });
    await drafts.finishCreate(scope, id(9), order);

    query.next(convertToParamMap({ plan: quote.planVersionId, period: 'Year', auto: '1' }));
    const page = render();

    http.expectOne(path).flush(acceptedMonthly);
    await page.update();
    http.expectOne(path + '/shops').flush(shopPage([singleShop]));
    await vi.waitFor(async () => {
      await page.update();
      expect(page.covered()).toEqual([singleShop.name]);
    });

    await vi.waitFor(() => {
      for (const req of http.match(path + '/payment')) {
        req.flush({ ...notStarted(), shopsTotal: 1, canStart: true });
      }
      const plansReq = http.match(API_BASE_URL + '/billing/plans');
      expect(plansReq).toHaveLength(1);
      plansReq[0].flush({
        items: [{
          planId: id(6), versionId: quote.planVersionId, versionNumber: 2, kind: 'single-shop', name: 'Starter',
          monthlyPricePaise: 27005, annualPricePaise: 270000, includedShops: 1, membersPerShop: 8,
          extraShopsOffered: false, extraShopMonthlyPricePaise: null, extraShopAnnualPricePaise: null,
          customerTermsVersion: 'terms/3', refundPolicyVersion: 'refund/2', eligiblePaidGraceDays: 7,
          billingTimeZone: 'Asia/Kolkata', developmentFixture: false,
          trialPolicy: { versionNumber: 1, durationDays: 14, activeMemberCap: 2, maxConcurrentTrialShops: 1, trialTermsVersion: 'trial/1' },
        }],
        nextCursor: null,
      });
    });
    http.expectOne(ordersPath(scope.account) + '/eligible-shops').flush({
      accountId: scope.account, orderId: null, items: [singleShop], nextCursor: null,
    });
    await page.update();

    const annualOrder = id(3);
    const annualQuote: Quote = {
      ...acceptedMonthly,
      orderId: annualOrder,
      period: 'Year',
      amountPaise: 270000,
      previewEndsAt: '2027-11-16T12:00:00Z',
      acceptance: null,
    };
    await vi.waitFor(() => {
      const createReq = http.expectOne({ method: 'POST', url: ordersPath(scope.account) });
      expect(createReq.request.body.period).toBe('Year');
      createReq.flush(annualQuote);
    });
    await vi.waitFor(() => {
      const shopsReq = http.expectOne(pathFor(scope.account, annualOrder) + '/shops');
      shopsReq.flush({
        accountId: scope.account, orderId: annualOrder, items: [singleShop], nextCursor: null,
      });
    });
    await vi.waitFor(async () => {
      await page.update();
      expect(page.element('quote-period')?.textContent?.trim()).toBe(en.billing.plans.annual);
    });
    expect(page.element('total')?.textContent).toBe('₹2,700.00');
    expect(page.element('preview-dates')?.textContent).toContain('16 Nov 2027');
  });

  function acceptedMonthlyQuote(singleHash: string): Quote {
    return {
      ...quote,
      period: 'Month',
      capacity: 1,
      shopCount: 1,
      shopHash: singleHash,
      acceptance: { operationKey: id(8), snapshotHash: quote.snapshotHash, acceptedAt: reviewTime },
    };
  }
});

describe('CheckoutService.shops', () => {
  it.each([
    ['count', shops.slice(0, 1)],
    ['shop-set hash', [{ ...shops[0], shopId: id(9) }, shops[1]]],
  ] as const)('refuses paged coverage with a mismatched %s', async (_, items) => {
    const coverage = TestBed.inject(CheckoutService).shops(scope, quote, () => true);
    const rejected = expect(coverage).rejects.toThrow('Invalid checkout shop set');
    const cursor = shops[0].shopId;
    http.expectOne(path + '/shops').flush({ ...shopPage([]), items: items.slice(0, 1), nextCursor: cursor });
    await Promise.resolve();
    http.expectOne(path + '/shops?after=' + cursor).flush({ ...shopPage([]), items: items.slice(1) });
    await rejected;
  });
});
