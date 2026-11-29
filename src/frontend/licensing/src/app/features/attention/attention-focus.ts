import { afterNextRender, type Injector } from '@angular/core';

export interface AttentionFocusSelectors {
  readonly row: string;
  readonly retry: string;
  readonly resultCount: string;
}

export type AttentionFocusTarget =
  | { readonly kind: 'row'; readonly index: number }
  | { readonly kind: 'retry' }
  | { readonly kind: 'results' };

/**
 * Moves focus after pagination or retry only when the keyboard user did not move to another control while the read
 * ran. A disabled or removed More/Retry button drops focus to `body`; this hands focus to the first new row, the
 * last surviving row on an empty continuation, the replacement Retry control on 409/503, or the result summary.
 */
export function restoreAttentionFocus(
  host: HTMLElement,
  injector: Injector,
  trigger: HTMLElement | undefined,
  selectors: AttentionFocusSelectors,
  target: AttentionFocusTarget,
) {
  afterNextRender(() => {
    const active = document.activeElement;
    const stillOwned = active === null || active === document.body || active === trigger || !!trigger?.contains(active);
    if (!stillOwned) return;
    const rows = host.querySelectorAll<HTMLElement>(selectors.row);
    let candidate: HTMLElement | null = null;
    if (target.kind === 'row') {
      candidate = rows[target.index] ?? rows[rows.length - 1] ?? host.querySelector<HTMLElement>(selectors.resultCount);
    } else if (target.kind === 'retry') {
      candidate = host.querySelector<HTMLElement>(selectors.retry) ?? host.querySelector<HTMLElement>('[role="alert"]');
    } else {
      candidate = rows[0] ?? host.querySelector<HTMLElement>(selectors.resultCount);
    }
    if (candidate?.isConnected) (candidate.querySelector<HTMLElement>('button') ?? candidate).focus();
  }, { injector });
}

/**
 * Hands focus from a removed retry trigger to its replacement outcome, alert, or replacement retry button
 * only when the keyboard user did not move focus elsewhere while the read was running.
 */
export function restoreTriggerFocus(
  host: HTMLElement,
  injector: Injector,
  trigger: HTMLElement | undefined,
  selectors: readonly string[],
) {
  if (!trigger) return;
  afterNextRender(() => {
    const active = document.activeElement;
    const stillOwned = active === null || active === document.body || active === trigger || trigger.contains(active);
    if (!stillOwned) return;
    for (const selector of selectors) {
      const candidate = host.querySelector<HTMLElement>(selector);
      if (candidate?.isConnected) {
        (candidate.querySelector<HTMLElement>('button') ?? candidate).focus();
        return;
      }
    }
  }, { injector });
}
