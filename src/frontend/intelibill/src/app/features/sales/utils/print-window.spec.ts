import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { openDetachedPrintWindow, openPrintWindow } from './print-window';

function stubLocalStorage(): Map<string, string> {
  const store = new Map<string, string>();
  const mockStorage: Storage = {
    get length() {
      return store.size;
    },
    clear: () => store.clear(),
    getItem: (key: string) => store.get(key) ?? null,
    key: (index: number) => Array.from(store.keys())[index] ?? null,
    removeItem: (key: string) => {
      store.delete(key);
    },
    setItem: (key: string, value: string) => {
      store.set(key, value);
    },
  };
  vi.stubGlobal('localStorage', mockStorage);
  return store;
}

describe('openPrintWindow', () => {
  afterEach(() => vi.restoreAllMocks());

  it('opens the print view in a new tab and reports nothing to recover', () => {
    const open = vi.spyOn(window, 'open').mockReturnValue({} as Window);

    expect(openPrintWindow('/sales/s-1/print?offline=1')).toBeNull();
    expect(open).toHaveBeenCalledWith('/sales/s-1/print?offline=1', '_blank');
  });

  it('hands back the URL when the browser blocks the window, so the cashier can still open it', () => {
    vi.spyOn(window, 'open').mockReturnValue(null);

    expect(openPrintWindow('/sales/s-1/print?offline=1')).toBe('/sales/s-1/print?offline=1');
  });
});

describe('openDetachedPrintWindow', () => {
  let store: Map<string, string>;

  beforeEach(() => {
    store = stubLocalStorage();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('passes noopener when a persisted local session exists so printing does not freeze the opener tab', () => {
    store.set('inventory.auth.session.local', '{"accessToken":"tok"}');
    const open = vi.spyOn(window, 'open').mockReturnValue(null);

    openDetachedPrintWindow('/sales/s-1/print?template=thermal');

    expect(open).toHaveBeenCalledWith('/sales/s-1/print?template=thermal', '_blank', 'noopener');
  });

  it('keeps the opener when no persisted local session exists so temporary sessionStorage auth transfers', () => {
    const open = vi.spyOn(window, 'open').mockReturnValue({} as Window);

    openDetachedPrintWindow('/sales/s-1/print?template=thermal');

    expect(open).toHaveBeenCalledWith('/sales/s-1/print?template=thermal', '_blank');
  });
});
