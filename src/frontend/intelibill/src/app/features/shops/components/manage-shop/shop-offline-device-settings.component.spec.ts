import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { vi } from 'vitest';

import { ShopContextService } from '../../../../core/context/shop-context.service';
import { LocaleFormattingService } from '../../../../core/i18n/locale-formatting.service';
import { NetworkStatusService } from '../../../../core/services/network-status.service';
import type { OfflineSalesDeviceSettings } from '../../../../core/storage/offline-sales-device-settings.storage';
import {
  OfflineSalesDeviceSettingsStorage,
} from '../../../../core/storage/offline-sales-device-settings.storage';
import {
  OfflineLicencePermitService,
  type OfflineIssuanceReadiness,
} from '../../../sales/services/offline-licence-permit.service';
import { OfflineSalesDeviceEnablementService } from '../../../sales/services/offline-sales-device-enablement.service';
import { ShopOfflineDeviceSettingsComponent } from './shop-offline-device-settings.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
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

  const licencePermit = {
    issuanceReadiness: vi.fn<OfflineLicencePermitService['issuanceReadiness']>(async () => 'ready'),
  };

  function setup(readiness: OfflineIssuanceReadiness = 'ready') {
    licencePermit.issuanceReadiness.mockResolvedValue(readiness);
    TestBed.configureTestingModule({
      imports: [
        ShopOfflineDeviceSettingsComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            'en-IN': {
              shops: {
                offline: {
                  statusCannotIssue: 'Cannot issue offline',
                  cannotIssue: {
                    noTrustedKey: 'This app build does not trust an offline signing key and cannot issue offline invoices.',
                    permitMissing: 'No offline permission is stored for this device yet.',
                    permitUnverified: 'The stored offline permission could not be verified on this device.',
                    permitNotCurrent: 'The stored offline permission has expired or was issued for another sign-in.',
                  },
                },
              },
            },
          },
          translocoConfig: {
            availableLangs: ['en-IN'],
            defaultLang: 'en-IN',
          },
          preloadLangs: true,
        }),
      ],
      providers: [
        { provide: ShopContextService, useValue: { scope: signal({ shopId: 'shop-1' }), dataRestricted: signal(false) } },
        { provide: LocaleFormattingService, useValue: { formatExactInstant: (v: string) => v } },
        { provide: NetworkStatusService, useValue: { canReachApi, checkConnectivity: vi.fn(async () => {}) } },
        { provide: OfflineSalesDeviceSettingsStorage, useValue: storage },
        { provide: OfflineSalesDeviceEnablementService, useValue: enablement },
        { provide: OfflineLicencePermitService, useValue: licencePermit },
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
    licencePermit.issuanceReadiness.mockClear();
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

  it('shows cannotIssue warning tag and reason while keeping remaining invoice count visible', async () => {
    const { fixture, component } = setup('noTrustedKey');

    await component.onEnableOfflineBilling();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.readinessState()).toBe('cannotIssue');
    expect(component.statusTone()).toBe('warn');
    expect(component.invoiceRemainingCount()).toBe(50);

    const host: HTMLElement = fixture.nativeElement;
    expect(host.querySelector('ib-tag')?.textContent?.trim()).toContain('Cannot issue offline');
    expect(host.querySelector('.offline-cannot-issue-notice')?.textContent?.trim()).toContain(
      'This app build does not trust an offline signing key and cannot issue offline invoices.',
    );
    expect(host.textContent).toContain('50');
  });

  it('explains that an expired or other sign-in permit cannot issue', async () => {
    const { fixture, component } = setup('permitNotCurrent');

    await component.onEnableOfflineBilling();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.readinessState()).toBe('cannotIssue');
    const host: HTMLElement = fixture.nativeElement;
    expect(host.querySelector('.offline-cannot-issue-notice')?.textContent?.trim()).toContain(
      'The stored offline permission has expired or was issued for another sign-in.',
    );
  });

  it('keeps the cannotIssue status without re-checking when only the device label is saved', async () => {
    const { fixture, component } = setup('permitMissing');
    await component.onEnableOfflineBilling();
    await fixture.whenStable();
    // The enablement stub returns the enabled settings without storing them.
    stored = component.deviceSettings();
    licencePermit.issuanceReadiness.mockClear();

    component.deviceLabel.set('Counter 2');
    component.onSaveLabel();
    fixture.detectChanges();

    expect(component.readinessState()).toBe('cannotIssue');
    await fixture.whenStable();
    expect(licencePermit.issuanceReadiness).not.toHaveBeenCalled();
    expect(component.readinessState()).toBe('cannotIssue');
  });
});
