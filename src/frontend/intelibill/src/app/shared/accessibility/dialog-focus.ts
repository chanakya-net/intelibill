export function captureFocus(document: Document): HTMLElement | null {
  const element = document.activeElement;
  return element instanceof HTMLElement && element !== document.body ? element : null;
}

function canFocus(element: HTMLElement | null): element is HTMLElement {
  return (
    !!element?.isConnected &&
    !element.matches(':disabled, [aria-disabled="true"]') &&
    !element.closest('[inert], [hidden]')
  );
}

export function restoreFocus(opener: HTMLElement | null, fallback: HTMLElement | null): void {
  const target = canFocus(opener) ? opener : canFocus(fallback) ? fallback : null;
  if (target?.matches('h1, h2') && !target.hasAttribute('tabindex')) {
    target.tabIndex = -1;
  }
  target?.focus();
}

/** Restore only focus dropped by the browser when an in-dialog control becomes unavailable. */
export function rehomeLostDialogFocus(
  document: Document,
  container: HTMLElement | null | undefined,
  previous: HTMLElement,
  open: boolean,
): void {
  if (
    !open ||
    !container ||
    (document.activeElement !== document.body && document.activeElement !== previous) ||
    (previous.isConnected && !previous.matches(':disabled'))
  ) {
    return;
  }
  (container.querySelector<HTMLElement>('[data-dialog-initial-focus]') ?? container).focus();
}
