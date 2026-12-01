import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { vi } from 'vitest';

import { ShopContextService } from '../../../../core/context/shop-context.service';
import { LocaleFormattingService } from '../../../../core/i18n/locale-formatting.service';
import { NetworkStatusService } from '../../../../core/services/network-status.service';
import {
  OfflineSalesDeviceSettings,
  OfflineSalesDeviceSettingsStorage,
} from '../../../../core/storage/offline-sales-device-settings.storage';
import { OfflineSalesDeviceEnablementService } from '../../../sales/services/offline-sales-device-enablement.service';
import { ShopOfflineDeviceSettingsComponent } from './shop-offline-device-settings.component';

describe('ShopOfflineDeviceSettingsComponent', () => {
  let stored: OfflineSalesDeviceSettings | null = null;
  const canReachApi = signal(true);

  const storage = {
    saved: signal<OfflineSalesDeviceSettings | null>(null),
    loadSettings: vi.fn((shopId: string) => {
      stored ??= {
        shopId,
        deviceId: 'dev-1',
        label: 'Counter 1',
        enabled: false,
        enabledAt: null,
        enabledByUserId: null,
        enabledByUserName: null,
        lastCompleteSnapshotAt: null,
        lastApiVerifiedAt: null,
        lastSnapshotWarningMarker: null,
        lastReservedLease: null,
      };
      return stored;
    }),
    updateSettings: vi.fn(
      (shopId: string, updater: (cur: OfflineSalesDeviceSettings) => OfflineSalesDeviceSettings) => {
        const next = updater(storage.loadSettings(shopId));
        stored = next;
        return next;
      },
    ),
  };

  const enablement = {
    step: signal<'idle' | 'reserving-lease' | 'loading-snapshot' | 'preparing-pack'>('idle'),
    enableForShop: vi.fn(async (shopId: string, label: string) => ({
      ok: true as const,
      settings: {
        ...storage.loadSettings(shopId),
        label,
        enabled: true,
        lastCompleteSnapshotAt: '2026-05-21T00:00:00.000Z',
        lastReservedLease: {
          leaseId: 'lease-1',
          fiscalYear: '2026-2027',
          remainingCount: 50,
          expiresAt: '2026-06-21T00:00:00.000Z',
        },
      },
      reloadRequired: false,
    })),
  };

  function setup() {
    TestBed.configureTestingModule({
      imports: [
        ShopOfflineDeviceSettingsComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: ShopContextService, useValue: { scope: signal({ shopId: 'shop-1' }), dataRestricted: signal(false) } },
        { provide: LocaleFormattingService, useValue: { formatExactInstant: (v: string) => v } },
        { provide: NetworkStatusService, useValue: { canReachApi, checkConnectivity: vi.fn(async () => {}) } },
        { provide: OfflineSalesDeviceSettingsStorage, useValue: storage },
        { provide: OfflineSalesDeviceEnablementService, useValue: enablement },
      ],
    });
    const fixture = TestBed.createComponent(ShopOfflineDeviceSettingsComponent);
    fixture.componentRef.setInput('shopId', 'shop-1');
    fixture.componentRef.setInput('canManage', true);
    fixture.componentRef.setInput('hasOperatingAccess', true);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance };
  }

  beforeEach(() => {
    stored = null;
    canReachApi.set(true);
    storage.loadSettings.mockClear();
    storage.updateSettings.mockClear();
    enablement.enableForShop.mockClear();
  });

  afterEach(() => TestBed.resetTestingModule());

  it('loads device settings for the selected shop and saves trimmed labels', () => {
    const { component } = setup();

    expect(component.deviceLabel()).toBe('Counter 1');
    component.deviceLabel.set('  Front Counter  ');
    component.onSaveLabel();

    expect(storage.updateSettings).toHaveBeenCalled();
    expect(component.deviceSettings()?.label).toBe('Front Counter');
  });

  it('enables offline billing and updates readiness state', async () => {
    const { component } = setup();

    expect(component.readinessState()).toBe('needsSetup');
    await component.onEnableOfflineBilling();

    expect(enablement.enableForShop).toHaveBeenCalledWith('shop-1', 'Counter 1');
    expect(component.readinessState()).toBe('enabled');
    expect(component.invoiceRemainingCount()).toBe(50);
  });
});
