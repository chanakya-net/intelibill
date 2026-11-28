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
