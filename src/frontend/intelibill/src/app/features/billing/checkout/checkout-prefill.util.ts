import type { ParamMap } from '@angular/router';
import type { PublishedPlan } from '../plans/billing-plans.service';
import type { PaymentDraft } from './checkout-drafts';
import type { CheckoutScope, CheckoutShop, CreateQuote, Period, Quote } from './checkout.models';

export interface CheckoutSelectionDefaults {
  readonly planId: string;
  readonly period: Period;
  readonly selectedShops: ReadonlySet<string>;
  readonly termId: string;
}

/** Resolves initial plan, period, shop and renewal selections from query params and eligible shops. */
export function resolveCheckoutDefaults(
  query: ParamMap | null | undefined,
  scope: CheckoutScope,
  plans: readonly PublishedPlan[],
  shops: readonly CheckoutShop[],
  current: CheckoutSelectionDefaults,
): CheckoutSelectionDefaults {
  const requestedPlan = query?.get('plan');
  const requestedPeriod = query?.get('period');
  const period: Period =
    requestedPeriod === 'Year' || requestedPeriod === 'Month' ? requestedPeriod : current.period;

  let planId = current.planId;
  if (requestedPlan && !planId && plans.some((plan) => plan.versionId === requestedPlan)) {
    planId = requestedPlan;
  }
  if (!plans.some((plan) => plan.versionId === planId)) {
    planId = '';
  }

  const eligible = new Set(shops.map((shop) => shop.shopId));
  const open = shops.filter((shop) => shop.termId === null);
  const selectedShops = new Set([...current.selectedShops].filter((shop) => eligible.has(shop)));
  if (selectedShops.size === 0) {
    const preferred =
      open.find((shop) => shop.shopId === scope.shopId) ?? (open.length === 1 ? open[0] : undefined);
    if (preferred) {
      selectedShops.add(preferred.shopId);
    }
  }

  const renewalIds = new Set(shops.map((shop) => shop.termId).filter((id): id is string => id !== null));
  let termId = renewalIds.has(current.termId) ? current.termId : '';
  if (!termId && open.length === 0 && renewalIds.size === 1) {
    termId = Array.from(renewalIds)[0] ?? '';
  }

  return { planId, period, selectedShops, termId };
}

/** Builds an unambiguous auto-quote payload when arriving from the hub plan cards (`?auto=1`). */
export function buildAutoQuoteSelection(
  query: ParamMap | null | undefined,
  plans: readonly PublishedPlan[],
  shops: readonly CheckoutShop[],
  selection: CheckoutSelectionDefaults,
): Omit<CreateQuote, 'operationKey'> | null {
  if (query?.get('auto') !== '1') {
    return null;
  }
  const chosenPlan = plans.find((plan) => plan.versionId === selection.planId);
  if (!chosenPlan) {
    return null;
  }
  const open = shops.filter((shop) => shop.termId === null);
  const renewalIds = new Set(shops.map((shop) => shop.termId).filter((id): id is string => id !== null));
  const ids = Array.from(selection.selectedShops).sort();

  if (renewalIds.size === 0 && open.length === 1 && ids.length === 1 && ids[0] === open[0].shopId) {
    return {
      planVersionId: chosenPlan.versionId,
      period: selection.period,
      shopIds: ids,
      extraShops: Math.max(0, ids.length - chosenPlan.includedShops),
      expectedRevision: 1,
      termId: null,
    };
  }
  if (open.length === 0 && renewalIds.size === 1 && selection.termId) {
    return {
      planVersionId: chosenPlan.versionId,
      period: selection.period,
      shopIds: [],
      extraShops: 0,
      expectedRevision: 1,
      termId: selection.termId,
    };
  }
  return null;
}

/**
 * True when an explicit new plan click (`?auto=1`) should discard a previously stored local draft:
 * either an unaccepted quote that expired or chose another plan/period, or an already-verified order.
 */
export function shouldReplaceHubDraft(
  query: ParamMap | null | undefined,
  restored: Quote,
  paymentDraft: PaymentDraft | null,
  nowMs: number,
): boolean {
  if (query?.get('auto') !== '1') {
    return false;
  }
  if (restored.acceptance) {
    return paymentDraft?.state === 'verified';
  }
  const requestedPlan = query.get('plan');
  const requestedPeriod = query.get('period');
  const expired = nowMs >= Date.parse(restored.expiresAt);
  const planChanged = !!requestedPlan && restored.planVersionId !== requestedPlan;
  const periodChanged =
    (requestedPeriod === 'Month' || requestedPeriod === 'Year') && restored.period !== requestedPeriod;
  return expired || planChanged || periodChanged;
}
