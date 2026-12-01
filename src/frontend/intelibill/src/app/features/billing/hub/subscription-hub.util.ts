import type { IbTagTone } from '@intelibill/ui';

import type { AuthSession } from '../../../core/auth/auth.models';
import type { BillingAccount } from '../services/billing-account.models';
import type { ShopSubscriptionStatus } from '../status/subscription-status.models';

export type HubTab = 'account' | 'permission' | 'plans' | 'status';

export function resolveActiveShopName(session: AuthSession | null): string {
  const shop = session?.shops?.find((row) => row.shopId === session.activeShopId);
  return shop?.shopName ?? '';
}

export function isSessionShopOwner(session: AuthSession | null): boolean {
  return (
    !!session?.activeShopId &&
    !!session.shops?.some((shop) => shop.shopId === session.activeShopId && shop.role === 'Owner')
  );
}

const VALID_TABS = new Set<HubTab>(['account', 'permission', 'plans', 'status']);

export function parseHubTab(raw: string | null | undefined): HubTab | null {
  return raw && VALID_TABS.has(raw as HubTab) ? (raw as HubTab) : null;
}

export function resolveSelectedBillingAccount(
  accounts: readonly BillingAccount[],
  explicitAccountId: string | null,
  linkedAccountId: string | null | undefined,
): BillingAccount | null {
  if (accounts.length === 0) {
    return null;
  }
  if (explicitAccountId) {
    const match = accounts.find((item) => item.accountId === explicitAccountId);
    if (match) {
      return match;
    }
  }
  const normalizedLinked = linkedAccountId?.toLowerCase();
  if (normalizedLinked) {
    const linked = accounts.find((item) => item.accountId.toLowerCase() === normalizedLinked);
    if (linked) {
      return linked;
    }
  }
  return accounts[0];
}

export function resolveHeaderPillTone(status: ShopSubscriptionStatus | null): IbTagTone {
  const state = status?.state;
  if (!state || state === 'PendingActivation' || state === 'Grace') {
    return 'warn';
  }
  if (state === 'Active' || state === 'Scheduled') {
    return 'success';
  }
  return 'danger';
}

export function isShopLinkedToAccount(
  status: ShopSubscriptionStatus | null,
  selected: BillingAccount | null,
): boolean {
  if (!status?.accountId) {
    return false;
  }
  return !selected || status.accountId.toLowerCase() === selected.accountId.toLowerCase();
}

export function hasActiveSubscriptionTerm(status: ShopSubscriptionStatus | null): boolean {
  return !!status?.term && (status.state === 'Active' || status.state === 'Grace' || status.state === 'Scheduled');
}

export function chooseInitialHubTab(state: {
  readonly activeShopId: string | null;
  readonly step1Done: boolean;
  readonly step2Done: boolean;
  readonly step3Done: boolean;
}): HubTab {
  if (!state.activeShopId) {
    return 'account';
  }
  if (state.step3Done) {
    return 'status';
  }
  if (!state.step1Done) {
    return 'account';
  }
  return state.step2Done ? 'plans' : 'permission';
}
