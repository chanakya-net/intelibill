import type { AccessAttentionKind } from '../attention/access-attention-api.service';

export type LinkedFocus = 'grant' | 'trial' | 'capacity';
export type LinkedKind = Extract<AccessAttentionKind, 'EndingException' | 'PendingCapacity' | 'DeliveryDeadLetter'>;

/** Item families each account-page focus may revalidate; the first entry is the default when no kind is linked. */
const focusKinds: Readonly<Record<LinkedFocus, readonly LinkedKind[]>> = {
  grant: ['EndingException'],
  trial: ['EndingException'],
  capacity: ['PendingCapacity', 'DeliveryDeadLetter'],
};

export function isLinkedFocus(value: string): value is LinkedFocus {
  return Object.hasOwn(focusKinds, value);
}

/**
 * Resolves the attention item kind to revalidate for a linked focus. A kind without a focus, or one the focus does
 * not own, is invalid rather than silently rewritten.
 */
export function linkedKind(focus: LinkedFocus | null, kind: string | null): LinkedKind | null | 'invalid' {
  if (focus === null) {
    return kind === null ? null : 'invalid';
  }

  const allowed = focusKinds[focus];
  if (kind === null) {
    return allowed[0];
  }

  return allowed.find((entry) => entry === kind) ?? 'invalid';
}

export const accountUuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const linkedAttentionFocusSelectors = [
  '#linked-attention-heading', '[data-testid="linked-attention-resolved"]', '[data-testid="linked-attention-retry"]',
  '[data-testid="linked-attention-denied"]', '[data-testid="linked-attention-session"]', '[data-testid="linked-attention-invalid"]',
] as const;

export const statusRetryFocusSelectors = [
  '[data-testid="provider-term"] h2', '[data-testid="account-status-empty"]',
  '[data-testid="account-status-retry"]', '[data-testid="account-status-alert"]',
  '[data-testid="focused-grant-panel"] h2', '[data-testid="focused-trial-panel"] h2',
  '[data-testid="account-inspector-heading"]',
] as const;

export type ParsedAccountLink =
  | { readonly state: 'empty' }
  | { readonly state: 'invalid' }
  | {
    readonly state: 'valid';
    readonly account: string;
    readonly focus: LinkedFocus | null;
    readonly term: string | null;
    readonly kind: LinkedKind | null;
    readonly item: string | null;
  };

export function parseAccountQueryLink(params: { get(name: string): string | null }): ParsedAccountLink {
  const account = params.get('account')?.trim().toLowerCase() ?? null;
  const rawFocus = params.get('focus')?.trim() ?? null;
  const term = params.get('term')?.trim().toLowerCase() ?? null;
  const shop = params.get('shop')?.trim().toLowerCase() ?? null;
  const item = params.get('item')?.trim().toLowerCase() ?? null;
  const rawKind = params.get('kind')?.trim() ?? null;
  if (!account && !rawFocus && !term && !shop && !item && !rawKind) return { state: 'empty' };

  const focus = rawFocus !== null && isLinkedFocus(rawFocus) ? rawFocus : null;
  const kind = rawFocus !== null && focus === null ? 'invalid' : linkedKind(focus, rawKind);
  const badUuid = (value: string | null) => value !== null && !accountUuidPattern.test(value);
  if (!account || !accountUuidPattern.test(account) || kind === 'invalid' || badUuid(term) || badUuid(shop) || badUuid(item)) {
    return { state: 'invalid' };
  }
  return { state: 'valid', account, focus, term, kind, item };
}
