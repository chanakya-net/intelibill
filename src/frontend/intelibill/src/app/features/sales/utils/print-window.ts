const LOCAL_SESSION_KEY = 'inventory.auth.session.local';

function hasPersistedLocalSession(): boolean {
  try {
    return typeof localStorage !== 'undefined' && localStorage.getItem(LOCAL_SESSION_KEY) !== null;
  } catch {
    return false;
  }
}

/**
 * Opens a print view in a new tab. Returns null when it opened, or the URL itself when the browser blocked the window,
 * so the caller can offer it as a link the cashier opens by hand.
 */
export function openPrintWindow(url: string): string | null {
  return window.open(url, '_blank') ? null : url;
}

/**
 * Opens an online print view in a new tab. When the session lives in localStorage, passes `noopener` so the print tab
 * runs in its own browsing context group and its synchronous `window.print()` dialog cannot freeze the POS tab.
 * Temporary sessions held only in sessionStorage keep the opener relationship so the new tab inherits auth state.
 */
export function openDetachedPrintWindow(url: string): void {
  if (hasPersistedLocalSession()) {
    window.open(url, '_blank', 'noopener');
    return;
  }
  window.open(url, '_blank');
}
