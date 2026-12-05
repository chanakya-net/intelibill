import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';

export type BillingTabId = 'payments' | 'review' | 'documents' | 'refunds' | 'report';

const BILLING_TAB_ROUTES: Readonly<Record<BillingTabId, string>> = {
  payments: '/payments',
  review: '/payments/review',
  documents: '/payments/documents',
  refunds: '/payments/refunds',
  report: '/reports/money',
};

export function buildBillingHubTabs(translate: (key: string) => string): readonly WorkspaceTabItem[] {
  return [
    { id: 'payments', label: translate('billingHub.tabs.payments'), purpose: translate('billingHub.purpose.payments') },
    { id: 'review', label: translate('billingHub.tabs.review'), purpose: translate('billingHub.purpose.review') },
    { id: 'documents', label: translate('billingHub.tabs.documents'), purpose: translate('billingHub.purpose.documents') },
    { id: 'refunds', label: translate('billingHub.tabs.refunds'), purpose: translate('billingHub.purpose.refunds') },
    { id: 'report', label: translate('billingHub.tabs.report'), purpose: translate('billingHub.purpose.report') },
  ];
}

export function billingHubRoute(tabId: string): string {
  return BILLING_TAB_ROUTES[tabId as BillingTabId] ?? '/payments';
}

export function billingHubQueryParams(tabId: string, account: string, order = ''): Record<string, string> {
  const params: Record<string, string> = {};
  if (account) {
    params['account'] = account;
  }
  if (order && tabId !== 'report') {
    params['order'] = order;
  }
  return params;
}
