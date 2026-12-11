import type { OfflineSalesDeviceSettings } from './offline-sales-device-settings.storage';
import { OfflineSalesDeviceSettingsStorage } from './offline-sales-device-settings.storage';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('OfflineSalesDeviceSettingsStorage', () => {
  let storage: OfflineSalesDeviceSettingsStorage;

  let originalLocalStorage: Storage | undefined;
  let originalCrypto: Crypto | undefined;
  let randomUuidCalls = 0;

  beforeEach(() => {
    storage = new OfflineSalesDeviceSettingsStorage();

    originalLocalStorage = (globalThis as { localStorage?: Storage }).localStorage as Storage | undefined;
    const store = new Map<string, string>();
    const mockLocalStorage: Storage = {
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
    } as unknown as Storage;

    Object.defineProperty(globalThis, 'localStorage', { configurable: true, value: mockLocalStorage });

    originalCrypto = globalThis.crypto;
    randomUuidCalls = 0;

    Object.defineProperty(globalThis, 'crypto', {
      configurable: true,
      value: {
        randomUUID: () => {
          randomUuidCalls += 1;
          return `uuid-${randomUuidCalls}`;
        },
      },
    });
  });

  afterEach(() => {
    if (originalLocalStorage) {
      Object.defineProperty(globalThis, 'localStorage', { configurable: true, value: originalLocalStorage });
    } else {

      delete (globalThis as { localStorage?: Storage }).localStorage;
    }

    if (originalCrypto) {
      Object.defineProperty(globalThis, 'crypto', { configurable: true, value: originalCrypto });
    } else {

      delete (globalThis as { crypto?: Crypto }).crypto;
    }
  });

  it('discards malformed persisted reconnect metadata', () => {
    const device = storage.getOrCreateDeviceId('shop-1');
    localStorage.setItem(`intelibill.offlineSales.deviceSettings.v1:shop-1:${device}`, JSON.stringify({
      enabled: 'false', permitRefreshNotice: 'unknown', permitAuthorityVerifiedAt: 'tomorrow',
      permitRetry: { leaseId: ' ', failures: '5', after: null },
    }));
    const settings = storage.loadSettings('shop-1');
    expect(settings?.enabled).toBe(false);
    expect(settings?.permitRefreshNotice).toBeUndefined();
    expect(settings?.permitAuthorityVerifiedAt).toBeUndefined();
    expect(settings?.permitRetry).toBeUndefined();
  });

  it('returns a stable device id per shop across repeated calls', () => {
    const first = storage.getOrCreateDeviceId('shop-1');
    const second = storage.getOrCreateDeviceId('shop-1');

    expect(first).toBeTruthy();
    expect(second).toBe(first);
  });

  it('creates different device ids for different shops', () => {
    const shop1 = storage.getOrCreateDeviceId('shop-1');
    const shop2 = storage.getOrCreateDeviceId('shop-2');

    expect(shop1).toBeTruthy();
    expect(shop2).toBeTruthy();
    expect(shop2).not.toBe(shop1);
  });

  it('round-trips settings via saveSettings/loadSettings', () => {
    const shopId = 'shop-1';
    const deviceId = storage.getOrCreateDeviceId(shopId);

    const settings: OfflineSalesDeviceSettings = {
      shopId,
      deviceId,
      label: 'Front counter',
      enabled: true,
      enabledAt: '2026-05-21T12:00:00.000Z',
      enabledByUserId: 'user-1',
      enabledByUserName: 'Owner',
      lastCompleteSnapshotAt: '2026-05-21T12:01:00.000Z',
      lastApiVerifiedAt: '2026-05-21T12:02:00.000Z',
      lastSnapshotWarningMarker: null,
      lastReservedLease: {
        leaseId: 'lease-1',
        fiscalYear: '2026',
        remainingCount: 12,
        expiresAt: '2026-12-31T23:59:59.000Z',
      },
      lastOfflinePermit: null,
    };

    storage.saveSettings(settings);
    const loaded = storage.loadSettings(shopId);

    expect(loaded).toEqual(settings);
  });

  it('falls back to default disabled settings when persisted JSON is corrupted', () => {
    const shopId = 'shop-1';
    const deviceIdKey = `intelibill.offlineSales.deviceId.v1:${shopId}`;
    const settingsKey = `intelibill.offlineSales.deviceSettings.v1:${shopId}:device-1`;

    localStorage.setItem(deviceIdKey, 'device-1');
    localStorage.setItem(settingsKey, '{this is not json');

    const loaded = storage.loadSettings(shopId);

    expect(loaded).toEqual({
      shopId,
      deviceId: 'device-1',
      label: '',
      enabled: false,
      enabledAt: null,
      enabledByUserId: null,
      enabledByUserName: null,
      lastCompleteSnapshotAt: null,
      lastApiVerifiedAt: null,
      lastSnapshotWarningMarker: null,
      lastReservedLease: null,
      lastOfflinePermit: null,
    });
  });

  it('reports whether any shop on this browser has offline billing enabled (the device then needs the pack)', () => {
    expect(storage.anyShopEnabled()).toBe(false);

    storage.updateSettings('shop-1', (current) => ({ ...current, label: 'Counter' }));
    localStorage.setItem('unrelated', JSON.stringify({ enabled: true }));
    localStorage.setItem('intelibill.offlineSales.deviceSettings.v1:shop-3:device-3', '{broken');
    expect(storage.anyShopEnabled()).toBe(false);

    storage.updateSettings('shop-2', (current) => ({ ...current, enabled: true }));
    expect(storage.anyShopEnabled()).toBe(true);

    storage.updateSettings('shop-2', (current) => ({ ...current, enabled: false }));
    expect(storage.anyShopEnabled()).toBe(false);
  });

  it('reports an unreadable store as unknown (null), never as "no shop enabled"', () => {
    storage.updateSettings('shop-2', (current) => ({ ...current, enabled: true }));
    vi.stubGlobal('localStorage', {
      get length(): number {
        throw new DOMException('blocked', 'SecurityError');
      },
    });
    try {
      expect(storage.anyShopEnabled()).toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
