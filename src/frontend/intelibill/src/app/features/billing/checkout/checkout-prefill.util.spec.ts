import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import type { PublishedPlan } from '../plans/billing-plans.service';
import type { PaymentDraft } from './checkout-drafts';
import type { CheckoutPayment } from './checkout-payment.models';
import {
  buildAutoQuoteSelection,
  needsServerPaymentCheckForHubDraft,
  resolveCheckoutDefaults,
  shouldReplaceHubDraft,
} from './checkout-prefill.util';
import type { CheckoutScope, CheckoutShop, Quote } from './checkout.models';

const id = (n: number) => `00000000-0000-4000-8000-00000000000${n}`;
const scope: CheckoutScope = { userId: id(1), shopId: id(2), account: id(3) };

const basicPlan: PublishedPlan = {
  planId: id(4),
  versionId: id(5),
  versionNumber: 1,
  kind: 'single-shop',
  name: 'Basic',
  includedShops: 1,
  membersPerShop: 3,
  monthlyPricePaise: 20000,
  annualPricePaise: 200000,
  extraShopsOffered: false,
  extraShopMonthlyPricePaise: null,
  extraShopAnnualPricePaise: null,
  eligiblePaidGraceDays: 7,
  billingTimeZone: 'Asia/Kolkata',
  customerTermsVersion: 'terms/1',
  refundPolicyVersion: 'refund/1',
  developmentFixture: false,
  trialPolicy: {
    versionNumber: 1,
    durationDays: 14,
    activeMemberCap: 2,
    maxConcurrentTrialShops: 1,
    trialTermsVersion: 'trial/1',
  },
};

const openShop: CheckoutShop = { shopId: id(2), name: 'Sample 1', termId: null };
const secondOpenShop: CheckoutShop = { shopId: id(6), name: 'Sample 2', termId: null };
const renewedShop: CheckoutShop = { shopId: id(2), name: 'Sample 1', termId: id(7) };

const baseQuote: Quote = {
  accountId: scope.account,
  orderId: id(8),
  reference: 'ORD-TEST',
  revision: 1,
  schemaVersion: 1,
  planVersionId: basicPlan.versionId,
  planName: 'Basic',
  planVersion: 1,
  period: 'Month',
  termId: null,
  amountPaise: 20000,
  currency: 'INR',
  priceBasis: 'TaxInclusiveFinal',
  capacity: 1,
  membersPerShop: 3,
  shopCount: 1,
  shopHash: 'a'.repeat(64),
  snapshotHash: 'b'.repeat(64),
  customerTermsVersion: 'terms/1',
  refundPolicyVersion: 'refund/1',
  billingTimeZone: 'Asia/Kolkata',
  previewStartsAt: '2026-12-01T00:00:00Z',
  previewEndsAt: '2027-01-01T00:00:00Z',
  expiresAt: '2026-12-01T00:15:00Z',
  startRule: 'Fulfilment',
  graceDaysIncluded: 7,
  developmentFixture: false,
  acceptance: null,
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('checkout-prefill.util', () => {
  it('pre-selects plan, period and active open shop from query params and builds auto-quote', () => {
    const query = convertToParamMap({ plan: basicPlan.versionId, period: 'Year', auto: '1' });
    const defaults = resolveCheckoutDefaults(query, scope, [basicPlan], [openShop], {
      planId: '',
      period: 'Month',
      selectedShops: new Set(),
      termId: '',
    });

    expect(defaults.planId).toBe(basicPlan.versionId);
    expect(defaults.period).toBe('Year');
    expect(Array.from(defaults.selectedShops)).toEqual([openShop.shopId]);
    expect(defaults.termId).toBe('');

    const command = buildAutoQuoteSelection(query, [basicPlan], [openShop], defaults);
    expect(command).toEqual({
      planVersionId: basicPlan.versionId,
      period: 'Year',
      shopIds: [openShop.shopId],
      extraShops: 0,
      expectedRevision: 1,
      termId: null,
    });
  });

  it('pre-selects the single open shop even without query params and skips auto-quote for multi-shop', () => {
    const defaultsNoQuery = resolveCheckoutDefaults(null, scope, [basicPlan], [openShop], {
      planId: '',
      period: 'Month',
      selectedShops: new Set(),
      termId: '',
    });
    expect(Array.from(defaultsNoQuery.selectedShops)).toEqual([openShop.shopId]);

    const query = convertToParamMap({ plan: basicPlan.versionId, period: 'Month', auto: '1' });
    const multiDefaults = resolveCheckoutDefaults(query, scope, [basicPlan], [openShop, secondOpenShop], {
      planId: '',
      period: 'Month',
      selectedShops: new Set(),
      termId: '',
    });
    expect(buildAutoQuoteSelection(query, [basicPlan], [openShop, secondOpenShop], multiDefaults)).toBeNull();
  });

  it('pre-selects and auto-quotes a single renewal when no open shops remain', () => {
    const query = convertToParamMap({ plan: basicPlan.versionId, period: 'Month', auto: '1' });
    const defaults = resolveCheckoutDefaults(query, scope, [basicPlan], [renewedShop], {
      planId: '',
      period: 'Month',
      selectedShops: new Set(),
      termId: '',
    });

    expect(defaults.termId).toBe(id(7));
    expect(buildAutoQuoteSelection(query, [basicPlan], [renewedShop], defaults)).toEqual({
      planVersionId: basicPlan.versionId,
      period: 'Month',
      shopIds: [],
      extraShops: 0,
      expectedRevision: 1,
      termId: id(7),
    });
  });

  it('replaces expired, mismatched-period, or already-verified drafts on ?auto=1 but preserves in-flight accepted payments', () => {
    const now = Date.parse('2026-12-01T00:05:00Z');
    const yearQuery = convertToParamMap({ plan: basicPlan.versionId, period: 'Year', auto: '1' });
    const sameQuery = convertToParamMap({ plan: basicPlan.versionId, period: 'Month', auto: '1' });

    expect(shouldReplaceHubDraft(yearQuery, baseQuote, null, now)).toBe(true);
    expect(shouldReplaceHubDraft(sameQuery, baseQuote, null, now)).toBe(false);
    expect(shouldReplaceHubDraft(sameQuery, baseQuote, null, Date.parse('2026-12-01T00:16:00Z'))).toBe(true);

    const acceptedQuote: Quote = {
      ...baseQuote,
      acceptance: { operationKey: id(9), snapshotHash: baseQuote.snapshotHash, acceptedAt: '2026-12-01T00:02:00Z' },
    };
    const pendingDraft: PaymentDraft = pendingPaymentDraft();
    const verifiedDraft: PaymentDraft = { ...pendingDraft, state: 'verified' };

    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, pendingDraft, now)).toBe(false);
    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, verifiedDraft, now)).toBe(true);
    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, null, now)).toBe(false);
    expect(needsServerPaymentCheckForHubDraft(yearQuery, acceptedQuote, null)).toBe(true);
    expect(needsServerPaymentCheckForHubDraft(yearQuery, acceptedQuote, pendingDraft)).toBe(false);
    expect(needsServerPaymentCheckForHubDraft(yearQuery, acceptedQuote, verifiedDraft)).toBe(false);

    const baseServerPayment: CheckoutPayment = {
      schemaVersion: 1,
      accountId: scope.account,
      orderId: baseQuote.orderId,
      attemptId: null,
      payment: 'NotStarted',
      fulfilment: 'NotFulfilled',
      access: 'NotApplicable',
      amountPaise: baseQuote.amountPaise,
      currency: 'INR',
      startedAt: null,
      verifiedAt: null,
      termId: null,
      termStartsAt: null,
      termEndsAt: null,
      shopsTotal: 1,
      shopsApplied: 0,
      canStart: true,
      launch: null,
    };

    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, null, now, baseServerPayment)).toBe(true);
    expect(shouldReplaceHubDraft(sameQuery, acceptedQuote, null, now, baseServerPayment)).toBe(false);
    expect(
      shouldReplaceHubDraft(sameQuery, acceptedQuote, null, Date.parse('2026-12-01T00:16:00Z'), baseServerPayment),
    ).toBe(true);

    const failedPayment: CheckoutPayment = { ...baseServerPayment, attemptId: id(9), payment: 'Failed', canStart: false };
    expect(
      shouldReplaceHubDraft(yearQuery, acceptedQuote, { ...pendingDraft, state: 'failed' }, now, failedPayment),
    ).toBe(true);

    const awaitingPayment: CheckoutPayment = {
      ...baseServerPayment,
      attemptId: id(9),
      payment: 'AwaitingPayment',
      canStart: false,
    };
    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, null, now, awaitingPayment)).toBe(false);

    const fulfilledExternally: CheckoutPayment = {
      ...baseServerPayment,
      attemptId: id(9),
      payment: 'Verified',
      fulfilment: 'Fulfilled',
      access: 'Applied',
      shopsApplied: 1,
      canStart: false,
    };
    expect(shouldReplaceHubDraft(yearQuery, acceptedQuote, null, now, fulfilledExternally)).toBe(true);
  });

  function pendingPaymentDraft(): PaymentDraft {
    return {
      schemaVersion: 1,
      userId: scope.userId,
      account: scope.account,
      order: baseQuote.orderId,
      command: null,
      attempt: id(9),
      state: 'pending',
    };
  }
});
