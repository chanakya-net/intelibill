import type { IbTagTone } from '@intelibill/ui';
import {
  LucideClipboardList,
  type LucideIconData,
  LucidePlus,
  LucideShoppingCart,
  LucideTrendingUp,
  LucideWallet,
} from '@lucide/angular';

import type { OfflineSalesVisibleQueueCounts } from '../../../sales/utils/offline-sale-sync.mapper';

export type DashboardPeriod = 'last7' | 'last30' | 'custom';

export interface DashboardQuickAction {
  readonly labelKey: string;
  readonly icon: LucideIconData;
  readonly route: string;
  readonly testId: string;
  readonly primary?: boolean;
  readonly shortcut?: string;
}

export interface DashboardDisplayAlert {
  readonly id: string;
  readonly badgeLabel?: string;
  readonly badgeLabelKey?: string;
  readonly tagTone: IbTagTone;
  readonly message: string;
  readonly actionRoute: string;
  readonly testId: string;
}

export interface TranslatableText {
  readonly key: string;
  readonly params?: Record<string, unknown>;
}

export const DASHBOARD_QUICK_ACTIONS: readonly DashboardQuickAction[] = [
  {
    labelKey: 'dashboard.quickActions.newSale',
    icon: LucideShoppingCart.icon,
    route: '/sales/new',
    testId: 'dashboard-quick-action-sales-new',
    primary: true,
    shortcut: 'N',
  },
  {
    labelKey: 'dashboard.quickActions.addInventory',
    icon: LucidePlus.icon,
    route: '/inventory/batch',
    testId: 'dashboard-quick-action-inventory-batch',
  },
  {
    labelKey: 'dashboard.quickActions.expenses',
    icon: LucideWallet.icon,
    route: '/expenses',
    testId: 'dashboard-quick-action-expenses',
  },
  {
    labelKey: 'dashboard.quickActions.purchaseOrders',
    icon: LucideClipboardList.icon,
    route: '/inventory/purchase-orders',
    testId: 'dashboard-quick-action-purchase-orders',
  },
  {
    labelKey: 'dashboard.quickActions.profitLoss',
    icon: LucideTrendingUp.icon,
    route: '/sales/profit-loss',
    testId: 'dashboard-quick-action-profit-loss',
  },
];

export function formatDateOnly(date: Date): string {
  const year = date.getFullYear();
  const month = `${date.getMonth() + 1}`.padStart(2, '0');
  const day = `${date.getDate()}`.padStart(2, '0');
  return `${year}-${month}-${day}`;
}

export function parseDateOnly(value: string): Date | null {
  if (!value) {
    return null;
  }
  const parsed = new Date(`${value}T00:00:00`);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
}

export function dashboardRangeTooLong(from: string, to: string): boolean {
  return !!from && !!to && Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`) >= 90 * 86_400_000;
}

export function dashboardRangeBound(value: string, days: number): string | null {
  if (!value) return null;
  const date = new Date(`${value}T00:00:00Z`);
  if (Number.isNaN(date.getTime())) return null;
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

export function formatOfflineQueueSummary(counts: OfflineSalesVisibleQueueCounts): string {
  const parts: string[] = [];
  if (counts.pending > 0) {
    parts.push(`${counts.pending} pending`);
  }
  if (counts.failed > 0) {
    parts.push(`${counts.failed} failed sync`);
  }
  if (counts.warning > 0) {
    parts.push(`${counts.warning} warning`);
  }
  if (counts.needsReview > 0) {
    parts.push(`${counts.needsReview} needs review`);
  }
  return parts.join(', ');
}
