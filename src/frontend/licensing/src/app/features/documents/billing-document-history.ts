import { computed, effect, inject, type Signal, untracked, type WritableSignal } from '@angular/core';
import { assertOrderSnapshotUnchanged, isReloadRefusal } from './billing-document-errors';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import { AdminSessionService } from '../auth/admin-session.service';
import { BillingDocumentApi, type InvoiceList } from './billing-document-api.service';

const BILLING_ROUTES: Readonly<Record<string, string>> = {
  payments: '/payments',
  review: '/payments/review',
  documents: '/payments/documents',
  refunds: '/payments/refunds',
  report: '/reports/money',
};

export function buildDocumentBillingTabs(translate: (key: string) => string): readonly WorkspaceTabItem[] {
  return [
    { id: 'payments', label: translate('billingHub.tabs.payments'), purpose: translate('billingHub.purpose.payments') },
    { id: 'review', label: translate('billingHub.tabs.review'), purpose: translate('billingHub.purpose.review') },
    { id: 'documents', label: translate('billingHub.tabs.documents'), purpose: translate('billingHub.purpose.documents') },
    { id: 'refunds', label: translate('billingHub.tabs.refunds'), purpose: translate('billingHub.purpose.refunds') },
    { id: 'report', label: translate('billingHub.tabs.report'), purpose: translate('billingHub.purpose.report') },
  ];
}

export function documentBillingTarget(tabId: string, account: string, order: string) {
  const queryParams: Record<string, string> = {};
  if (account) queryParams['account'] = account;
  if (order && tabId !== 'report') queryParams['order'] = order;
  return { route: BILLING_ROUTES[tabId] ?? '/payments/documents', queryParams };
}

export function watchInvoiceHistory(
  account: Signal<string>,
  order: Signal<string>,
  busy: Signal<boolean>,
  allowed: Signal<boolean>,
  view: WritableSignal<InvoiceList | null>,
  predecessorChanged: () => void,
  denied: () => void,
  readError: (error: unknown) => void,
) {
  const updates = injectFinanceUpdates();
  const api = inject(BillingDocumentApi);
  const session = inject(AdminSessionService);
  const scope = computed(() => ({ admin: session.adminId(), session: session.sessionId(), account: account(), order: order() }));
  let seen: ReturnType<typeof updates> | undefined;
  effect(onCleanup => {
    const hint = updates();
    const owner = scope();
    if (!allowed() || !owner.admin || !owner.session || !owner.account || !owner.order) return;
    if (hint.denied) {
      untracked(denied);
      return;
    }
    if (!hint.version || seen === hint || busy()) return;
    const previous = untracked(view);
    if (!previous) return;
    let active = true;
    onCleanup(() => { active = false; });
    const current = () => active && scope() === owner && allowed() && !busy() && view() === previous && updates() === hint;
    void api.list({ ...owner, admin: owner.admin, session: owner.session }).then(fresh => {
      if (!current()) return;
      seen = hint;
      if (fresh.documents[0]?.versionId !== previous.documents[0]?.versionId ||
          fresh.order.snapshotHash !== previous.order.snapshotHash) predecessorChanged();
      const tail = fresh.documents.at(-1);
      const overlap = tail ? previous.documents.findIndex(row => row.versionId === tail.versionId) : -1;
      view.set(overlap < 0 ? fresh : { ...fresh, documents: [...fresh.documents, ...previous.documents.slice(overlap + 1)] });
    }).catch((error: unknown) => {
      if (current()) readError(error);
    });
  });
}

export async function readInvoicePreview<T extends { readonly order: InvoiceList['order'] }>(
  current: () => boolean,
  view: Signal<InvoiceList | null>,
  read: () => Promise<T>,
  apply: (value: T) => void,
  reload: () => Promise<boolean>,
) {
  if (!current()) return;
  try {
    const result = await read();
    if (!current()) return;
    assertOrderSnapshotUnchanged(view()?.order, result.order);
    apply(result);
  } catch (error) {
    if (current() && isReloadRefusal(error) && await reload()) return;
    throw error;
  }
}
