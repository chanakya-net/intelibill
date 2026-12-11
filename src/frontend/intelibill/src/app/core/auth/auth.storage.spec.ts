import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AuthStorage } from './auth.storage';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AuthStorage remembered identifier', () => {
  const LAST_IDENTIFIER_KEY = 'inventory.auth.last-identifier';
  const LAST_EMAIL_KEY = 'inventory.auth.last-email';

  let storage: AuthStorage;
  let backingStore: Map<string, string>;

  beforeEach(() => {
    backingStore = new Map<string, string>();
    const mockLocalStorage: Storage = {
      length: 0,
      clear: () => {
        backingStore.clear();
      },
      getItem: (key: string) => backingStore.get(key) ?? null,
      key: (index: number) => Array.from(backingStore.keys())[index] ?? null,
      removeItem: (key: string) => {
        backingStore.delete(key);
      },
      setItem: (key: string, value: string) => {
        backingStore.set(key, value);
      },
    };
    vi.stubGlobal('localStorage', mockLocalStorage);
    storage = new AuthStorage();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('writes remembered identifier to the new key', () => {
    storage.saveLastIdentifier('user@example.com');

    expect(localStorage.getItem(LAST_IDENTIFIER_KEY)).toBe('user@example.com');
  });

  it('reads remembered identifier from new key first', () => {
    localStorage.setItem(LAST_EMAIL_KEY, 'legacy@example.com');
    localStorage.setItem(LAST_IDENTIFIER_KEY, 'current@example.com');

    expect(storage.getLastIdentifier()).toBe('current@example.com');
  });

  it('falls back to legacy last-email key when new key is missing', () => {
    localStorage.setItem(LAST_EMAIL_KEY, 'legacy@example.com');

    expect(storage.getLastIdentifier()).toBe('legacy@example.com');
  });

  it('returns empty string when neither identifier key exists', () => {
    expect(storage.getLastIdentifier()).toBe('');
  });

  it('clears both new and legacy remembered keys', () => {
    localStorage.setItem(LAST_IDENTIFIER_KEY, 'current@example.com');
    localStorage.setItem(LAST_EMAIL_KEY, 'legacy@example.com');

    storage.clearLastIdentifier();

    expect(localStorage.getItem(LAST_IDENTIFIER_KEY)).toBeNull();
    expect(localStorage.getItem(LAST_EMAIL_KEY)).toBeNull();
  });

  it('falls back to signed-out defaults when localStorage access is denied', () => {
    denyLocalStorage();

    expect(storage.loadSession()).toBeNull();
    expect(storage.getLanguage()).toBe('en-IN');
    expect(storage.getLastIdentifier()).toBe('');
  });

  it('restores a temporary session when localStorage access is denied', () => {
    const session = {
      accessToken: 'access',
      refreshToken: 'refresh',
      accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
      refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
      rememberMe: false,
      user: { id: 'user-1', email: 'user@example.com', phoneNumber: null, firstName: 'Test', lastName: 'User' },
      activeShopId: null,
      shops: [],
      sessionId: 'temporary-session',
    };
    storage.saveSession(session);
    denyLocalStorage();

    try {
      expect(storage.loadSession()).toEqual(session);
    } finally {
      sessionStorage.removeItem('inventory.auth.session.temporary');
    }
  });

  function denyLocalStorage(): void {
    Object.defineProperty(globalThis, 'localStorage', {
      configurable: true,
      get() {
        throw new DOMException('Storage denied', 'SecurityError');
      },
    });
  }

  it('keeps the device session id across a reload', () => {
    const session = {
      accessToken: 'access',
      refreshToken: 'refresh',
      accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
      refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
      rememberMe: true,
      user: { id: 'user-1', email: 'user@example.com', phoneNumber: null, firstName: 'Test', lastName: 'User' },
      activeShopId: null,
      shops: [],
      sessionId: 'session-1',
    };

    storage.saveSession(session);

    expect(storage.loadSession()?.sessionId).toBe('session-1');
  });
});
