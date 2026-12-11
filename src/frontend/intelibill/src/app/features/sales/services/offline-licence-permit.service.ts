import { Injectable, inject } from '@angular/core';

import { AuthService } from '../../../core/auth/auth.service';
import { InvoiceLeaseIndexedDbService, type InvoiceLeaseSnapshot } from '../../../core/storage/invoice-lease-indexeddb.service';
import { OfflinePermitClockIndexedDbService } from '../../../core/storage/offline-permit-clock-indexeddb.service';
import { OfflineSalesDeviceSettingsStorage } from '../../../core/storage/offline-sales-device-settings.storage';
import { TillContextService } from '../../tills/services/till-context.service';
import {
  isValidLeaseLicenceEvidence,
  parseInstantNanos,
  toOfflinePermitDisplaySummary,
  verifyDeliveredOfflineLicencePermit,
  type OfflineLicencePermitBinding,
  type OfflineLicensePermitPayload,
  type StoredOfflineLicencePermit,
} from '../utils/offline-licence-permit';
import {
  OFFLINE_PERMIT_PUBLIC_KEYS,
  storedMatchesSigned,
  verifyOfflinePermitSignature,
} from '../utils/offline-permit-signature';

export type OfflineIssuanceReadiness =
  | 'ready'
  | 'noTrustedKey'
  | 'permitMissing'
  | 'permitUnverified'
  | 'permitNotCurrent';

const NANOS_PER_MS = 1_000_000n;

@Injectable({ providedIn: 'root' })
export class OfflineLicencePermitService {
  private readonly auth = inject(AuthService);
  private readonly settingsStorage = inject(OfflineSalesDeviceSettingsStorage);
  private readonly leaseDb = inject(InvoiceLeaseIndexedDbService);
  private readonly tillContext = inject(TillContextService, { optional: true });
  private readonly clock = inject(OfflinePermitClockIndexedDbService);
  private readonly publicKeys = inject(OFFLINE_PERMIT_PUBLIC_KEYS);

  activeLeaseId(shopId: string): string | null {
    return this.settingsStorage.loadSettings(shopId)?.lastReservedLease?.leaseId ?? null;
  }

  async issuanceReadiness(shopId: string): Promise<OfflineIssuanceReadiness> {
    if (Object.keys(this.publicKeys).length === 0) {
      return 'noTrustedKey';
    }

    const settings = this.settingsStorage.loadSettings(shopId);
    if (!settings?.deviceId || !settings.lastReservedLease?.fiscalYear) {
      return 'permitMissing';
    }

    let lease: InvoiceLeaseSnapshot | null;
    try {
      lease = await this.leaseDb.loadLease(
        shopId,
        settings.deviceId,
        settings.lastReservedLease.fiscalYear,
      );
    } catch {
      return 'permitMissing';
    }

    const stored = lease?.offlinePermit;
    if (!lease || !stored) {
      return 'permitMissing';
    }

    const verified = await verifyOfflinePermitSignature(stored.signedPermit, this.publicKeys);
    if (!verified || !storedMatchesSigned(stored, verified.keyId, verified.payload)) {
      return 'permitUnverified';
    }

    const current = this.permitIsCurrent(verified.payload, lease, shopId, settings.deviceId);
    return current ? 'ready' : 'permitNotCurrent';
  }

  /**
   * The bounds issuing enforces that are known here: this sign-in, this device, this lease and its licence
   * grant, inside the signed window. The snapshot, clock and till are left to the counter, where they are known.
   */
  private permitIsCurrent(
    signed: OfflineLicensePermitPayload,
    lease: InvoiceLeaseSnapshot,
    shopId: string,
    deviceId: string,
  ): boolean {
    const session = this.auth.session();
    const evidence = lease.licenceEvidence;
    if (!session || !isValidLeaseLicenceEvidence(evidence)) {
      return false;
    }

    const matchesSignedAuthority = () => signed.shopId === shopId &&
      signed.userId === session.user?.id &&
      signed.sessionId === session.sessionId &&
      signed.deviceId === deviceId &&
      signed.leaseId === lease.leaseId &&
      signed.grantId === evidence.grantId &&
      signed.grantSha256 === evidence.grantSha256;
    const scopeMatches =
      matchesSignedAuthority();
    if (!scopeMatches) {
      return false;
    }

    const notBefore = parseInstantNanos(signed.notBefore);
    const validUntil = parseInstantNanos(signed.validUntil);
    const leaseExpires = parseInstantNanos(lease.expiresAt);
    if (notBefore === null || validUntil === null || leaseExpires === null || validUntil > leaseExpires) {
      return false;
    }

    const now = BigInt(Date.now()) * NANOS_PER_MS;
    return now >= notBefore && now < validUntil;
  }

  async resolveBinding(shopId: string): Promise<OfflineLicencePermitBinding | null> {
    const session = this.auth.session();
    if (!session || session.activeShopId !== shopId || !session.user?.id) return null;

    const settings = this.settingsStorage.loadSettings(shopId);
    if (
      !settings?.deviceId ||
      !settings.lastReservedLease?.fiscalYear ||
      settings.enabledByUserId !== session.user.id
    ) {
      return null;
    }

    const lease = await this.leaseDb.loadLease(shopId, settings.deviceId, settings.lastReservedLease.fiscalYear);
    return this.bindingForLease(lease, shopId, session.user.id, settings.deviceId);
  }

  bindingForLease(
    lease: InvoiceLeaseSnapshot | null,
    shopId: string,
    userId: string,
    deviceId: string,
  ): OfflineLicencePermitBinding | null {
    if (
      !lease ||
      lease.shopId !== shopId ||
      lease.deviceId !== deviceId ||
      !isValidLeaseLicenceEvidence(lease.licenceEvidence)
    ) {
      return null;
    }

    const expiresMs = Date.parse(lease.expiresAt);
    if (!Number.isFinite(expiresMs) || expiresMs <= Date.now()) return null;

    const tillSessionId = this.tillContext?.enabled() ? (this.tillContext.selected()?.id ?? null) : null;
    return {
      shopId,
      userId,
      deviceId,
      fiscalYear: lease.fiscalYear,
      leaseId: lease.leaseId,
      leaseExpiresAt: lease.expiresAt,
      grantId: lease.licenceEvidence.grantId,
      grantSha256: lease.licenceEvidence.grantSha256,
      tillSessionId,
    };
  }

  async acceptDeliveredPermitUnderLock(
    binding: OfflineLicencePermitBinding,
    record: unknown,
    snapshotId: string,
    snapshotCompletedAt: string,
  ): Promise<StoredOfflineLicencePermit | null> {
    const session = this.auth.session();
    if (!session || session.activeShopId !== binding.shopId || session.user?.id !== binding.userId) return null;

    const verified = verifyDeliveredOfflineLicencePermit(record, {
      binding,
      snapshotId,
      snapshotCompletedAt,
      sessionId: session.sessionId ?? null,
    });
    if (!verified) return null;

    const stored = await this.leaseDb.attachPermitUnderLock(binding.shopId, binding.deviceId, binding.fiscalYear, verified);
    if (!stored) return null;

    const summary = toOfflinePermitDisplaySummary(stored);
    this.settingsStorage.updateSettings(binding.shopId, (current) =>
      current.lastReservedLease?.leaseId === stored.leaseId ? { ...current, lastOfflinePermit: summary } : current,
    );
    await this.establishClockEvidence(stored, session.sessionId ?? null);
    return stored;
  }

  /**
   * A permit that just arrived over the authenticated stream carries a fresh signed server time. Only when its
   * signature verifies against this build's pins, for this very session, does that time become the clock checkpoint
   * offline issuance is judged against. A failure here never undoes the stored permit; issuance simply stays refused.
   */
  async establishClockEvidence(stored: StoredOfflineLicencePermit, sessionId: string | null): Promise<void> {
    try {
      const verified = await verifyOfflinePermitSignature(stored.signedPermit, this.publicKeys);
      const issuedAt = verified ? parseInstantNanos(verified.payload.issuedAt) : null;
      if (!verified || issuedAt === null || !sessionId || verified.payload.sessionId !== sessionId) return;
      await this.clock.rebase({
        shopId: verified.payload.shopId,
        deviceId: verified.payload.deviceId,
        userId: verified.payload.userId,
        sessionId: verified.payload.sessionId,
        permitId: verified.payload.permitId,
        serverObservedAt: verified.payload.issuedAt,
        serverObservedMs: Number(issuedAt / 1_000_000n),
      });
    } catch {
      // Storage or crypto unavailable: no checkpoint, so issuance asks for an online verification.
    }
  }
}
