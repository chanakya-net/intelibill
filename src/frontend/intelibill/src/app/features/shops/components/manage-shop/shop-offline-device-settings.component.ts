import {
  ChangeDetectionStrategy,
  Component,
  Input,
  computed,
  effect,
  inject,
  input,
  resource,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbErrorBannerComponent, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { ShopContextService } from '../../../../core/context/shop-context.service';
import { LocaleFormattingService } from '../../../../core/i18n/locale-formatting.service';
import { OfflinePackService } from '../../../../core/service-worker/offline-pack.service';
import { NetworkStatusService } from '../../../../core/services/network-status.service';
import {
  type OfflineSalesDeviceSettings,
  OfflineSalesDeviceSettingsStorage,
} from '../../../../core/storage/offline-sales-device-settings.storage';
import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import { OfflineLicencePermitService, type OfflineIssuanceReadiness } from '../../../sales/services/offline-licence-permit.service';
import { OfflineSalesDeviceEnablementService } from '../../../sales/services/offline-sales-device-enablement.service';
import {
  formatOfflinePackVersion,
  formatOfflineSnapshotAgeLabel,
  getOfflineInvoiceRemainingCount,
  getOfflinePermitDisplayState,
  getOfflineReadinessState,
  offlineEnablementErrorKeyForReason,
  offlineEnablementProgressKey,
  type OfflineReadinessState,
} from './manage-shop-offline.helper';

@Component({
  selector: 'app-shop-offline-device-settings',
  standalone: true,
  imports: [FormsModule, TranslocoPipe, LocaleInstantPipe, IbButtonDirective, IbErrorBannerComponent, IbTagComponent],
  host: { '(window:storage)': 'onOfflineStorageChange($event)' },
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-offline-device-settings.component.html',
  styleUrl: './shop-offline-device-settings.component.scss',
})
export class ShopOfflineDeviceSettingsComponent {
  private readonly shopContext = inject(ShopContextService);
  readonly networkStatus = inject(NetworkStatusService);
  private readonly offlineDeviceSettingsStorage = inject(OfflineSalesDeviceSettingsStorage);
  private readonly offlineDeviceEnablement = inject(OfflineSalesDeviceEnablementService);
  private readonly offlineLicencePermit = inject(OfflineLicencePermitService);
  private readonly offlinePack = inject(OfflinePackService);
  private readonly localeFormatting = inject(LocaleFormattingService);

  readonly shopId = input.required<string>();
  readonly canManage = input(false);
  readonly hasOperatingAccess = input(false);
  @Input() disabled = false;

  readonly isEnablePending = signal(false);
  readonly deviceSettings = signal<OfflineSalesDeviceSettings | null>(null);
  readonly deviceLabel = signal('');
  readonly enablementErrorKey = signal('');
  // Names the lease and permit this device holds. A write that changes neither (a label, a snapshot time)
  // must not re-check: the check drops its answer while it runs, and the status would flicker.
  private readonly issuanceReadinessSubject = computed(
    () => {
      const settings = this.deviceSettings();
      if (!settings?.enabled) {
        return undefined;
      }
      const held = [
        settings.deviceId,
        settings.lastReservedLease?.leaseId,
        settings.lastOfflinePermit?.permitId,
        settings.permitRefreshNotice,
      ];
      return { shopId: this.shopId(), held: held.join('|') };
    },
    { equal: (a, b) => a?.shopId === b?.shopId && a?.held === b?.held },
  );
  // No value while offline billing is disabled on this device.
  private readonly issuanceReadinessCheck = resource({
    params: () => this.issuanceReadinessSubject(),
    loader: ({ params }) => this.offlineLicencePermit.issuanceReadiness(params.shopId),
  });
  readonly issuanceReadiness = computed<OfflineIssuanceReadiness | undefined>(() =>
    this.issuanceReadinessCheck.hasValue() ? this.issuanceReadinessCheck.value() : undefined,
  );

  readonly offlinePackStatus = this.offlinePack.status;
  readonly offlinePackNeedsUpdate = this.offlinePack.reloadRequired;
  readonly offlinePackVersion = computed(() => formatOfflinePackVersion(this.offlinePackStatus()));
  readonly enablementProgressKey = computed(() =>
    offlineEnablementProgressKey(this.offlineDeviceEnablement.step()),
  );
  readonly permitDisplay = computed(() => getOfflinePermitDisplayState(this.deviceSettings()));

  readonly permitNotice = computed(() => {
    if (!this.deviceSettings()?.enabled) {
      return undefined;
    }
    if (this.shopContext.scope()?.shopId === this.shopId() && this.shopContext.dataRestricted()) {
      return 'suspended';
    }
    return this.deviceSettings()?.permitRefreshNotice;
  });

  readonly permitLastVerifiedLabel = computed(() => {
    if (!this.deviceSettings()?.enabled) {
      return '';
    }
    const verified = this.deviceSettings()?.permitAuthorityVerifiedAt;
    return verified ? this.localeFormatting.formatExactInstant(verified) : '';
  });

  readonly permitDeadlineLabel = computed(() => {
    const display = this.permitDisplay();
    return display.kind === 'deadline' ? this.localeFormatting.formatExactInstant(display.validUntil) : '';
  });

  readonly readinessState = computed<OfflineReadinessState>(() =>
    getOfflineReadinessState(this.shopId(), this.deviceSettings(), this.issuanceReadiness()),
  );

  readonly isPackIncomplete = computed(
    () => this.readinessState() === 'enabled' && this.offlinePackStatus()?.state === 'incomplete',
  );

  readonly statusTone = computed<IbTagTone>(() => {
    const state = this.readinessState();
    if (state === 'cannotIssue') {
      return 'warn';
    }
    if (state !== 'enabled') {
      return 'neutral';
    }
    return this.isPackIncomplete() ? 'warn' : 'success';
  });

  readonly statusLabelKey = computed<string>(() => {
    const state = this.readinessState();
    if (state === 'cannotIssue') {
      return 'shops.offline.statusCannotIssue';
    }
    if (state === 'enabled') {
      return this.isPackIncomplete()
        ? 'offlineSalesDevice.statusPackIncomplete'
        : 'offlineSalesDevice.statusEnabled';
    }
    return 'offlineSalesDevice.statusNeedsSetup';
  });

  readonly cannotIssueReasonKey = computed<string>(() => {
    if (this.readinessState() !== 'cannotIssue') {
      return '';
    }
    switch (this.issuanceReadiness()) {
      case 'noTrustedKey':
        return 'shops.offline.cannotIssue.noTrustedKey';
      case 'permitMissing':
        return 'shops.offline.cannotIssue.permitMissing';
      case 'permitUnverified':
        return 'shops.offline.cannotIssue.permitUnverified';
      case 'permitNotCurrent':
        return 'shops.offline.cannotIssue.permitNotCurrent';
      default:
        return '';
    }
  });

  readonly snapshotAgeLabel = computed(() =>
    formatOfflineSnapshotAgeLabel(this.deviceSettings()?.lastCompleteSnapshotAt),
  );

  readonly invoiceRemainingCount = computed(() =>
    getOfflineInvoiceRemainingCount(this.deviceSettings()),
  );

  readonly canEnable = computed(
    () => this.canManage() && this.hasOperatingAccess() && this.networkStatus.canReachApi(),
  );

  constructor() {
    effect(() => {
      const saved = this.offlineDeviceSettingsStorage.saved();
      if (saved && saved.shopId === this.shopId()) {
        this.deviceSettings.set(saved);
      }
    });

    effect(() => {
      const id = this.shopId();
      this.enablementErrorKey.set('');
      if (!id) {
        this.deviceSettings.set(null);
        this.deviceLabel.set('');
        return;
      }
      const settings = this.offlineDeviceSettingsStorage.loadSettings(id);
      this.deviceSettings.set(settings);
      this.deviceLabel.set(settings?.label ?? '');
    });
  }

  onOfflineStorageChange(event: StorageEvent): void {
    const settings = this.deviceSettings();
    if (settings && event.key === `intelibill.offlineSales.deviceSettings.v1:${settings.shopId}:${settings.deviceId}`) {
      this.deviceSettings.set(this.offlineDeviceSettingsStorage.loadSettings(settings.shopId));
    }
  }

  onSaveLabel(): void {
    const id = this.shopId();
    if (!id) {
      return;
    }
    const next = this.offlineDeviceSettingsStorage.updateSettings(id, (current) => ({
      ...current,
      label: this.deviceLabel().trim(),
    }));
    this.deviceSettings.set(next);
  }

  async onEnableOfflineBilling(): Promise<void> {
    if (this.disabled || this.isEnablePending()) {
      return;
    }
    const id = this.shopId();
    if (!id || !this.canManage() || !this.hasOperatingAccess()) {
      return;
    }
    await this.networkStatus.checkConnectivity();
    if (id !== this.shopId() || !this.hasOperatingAccess()) {
      return;
    }
    if (!this.networkStatus.canReachApi()) {
      this.enablementErrorKey.set('offlineSalesDevice.errors.apiUnreachable');
      return;
    }
    this.isEnablePending.set(true);
    this.enablementErrorKey.set('');
    try {
      const result = await this.offlineDeviceEnablement.enableForShop(id, this.deviceLabel().trim());
      if (!result.ok) {
        this.enablementErrorKey.set(
          offlineEnablementErrorKeyForReason(result.reason, result.errorCode, result.packFailure),
        );
        return;
      }
      this.deviceSettings.set(result.settings);
      this.deviceLabel.set(result.settings.label);
    } finally {
      this.isEnablePending.set(false);
    }
  }
}
