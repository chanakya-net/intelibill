import type { AccessOverview, TimelineItem } from './access-reporting-api.service';

export interface WorkflowLink {
  readonly key: string;
  readonly path: string;
  readonly query: Record<string, string>;
}

/** Existing permission-checked destinations only; each still re-checks its own grant and recent MFA. */
export function workflowLinks(overview: AccessOverview | null, grants: readonly string[], account: string | null,
  shop: string | null): WorkflowLink[] {
  if (!overview || !account) return [];
  const has = (partition: string) => (overview.partitions as readonly string[]).includes(partition);
  const links: WorkflowLink[] = [];
  if (has('Restrictions') && grants.some(grant => grant === 'support' || grant === 'security-administrator'))
    links.push({ key: 'restrictions', path: '/restrictions', query: { account, ...(shop ? { shop } : {}) } });
  if (has('Closures') && grants.includes('licensing-manager'))
    links.push({ key: 'reopening', path: '/restrictions/reopening', query: { account } });
  links.push({ key: 'status', path: '/accounts', query: {} });
  return links;
}

/** A recorded payment opens the existing Billing payment review for that exact order. */
export function paymentLink(item: TimelineItem, grants: readonly string[], account: string | null): WorkflowLink | null {
  const order = item.commercial?.orderId;
  return order && account && grants.includes('billing')
    ? { key: 'payment', path: '/payments', query: { account, order } } : null;
}

/** A recorded refund decision opens the existing Billing refund approval for that exact request. */
export function refundLink(item: TimelineItem, grants: readonly string[], account: string | null): WorkflowLink | null {
  const request = item.commercial?.refundRequestId;
  return request && account && grants.includes('billing')
    ? { key: 'refund', path: `/payments/refunds/${encodeURIComponent(account)}/${encodeURIComponent(request)}/approve`, query: {} }
    : null;
}

export function timelineLinks(item: TimelineItem, grants: readonly string[], account: string | null): WorkflowLink[] {
  return [paymentLink(item, grants, account), refundLink(item, grants, account)].filter(link => link !== null);
}
