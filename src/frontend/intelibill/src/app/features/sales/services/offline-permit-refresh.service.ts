import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { underOfflineAuthorityLock } from '../../../core/storage/offline-issuance-lock';
import { OfflineSalesSnapshotIndexedDbService } from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { OfflinePermitClockIndexedDbService } from '../../../core/storage/offline-permit-clock-indexeddb.service';
import { readRestriction } from '../../../core/context/shop-context.service';
import { AuthService } from '../../../core/auth/auth.service';
import {
  InvoiceLeaseIndexedDbService,
  INVOICE_LEASE_RENEWAL_THRESHOLD,
  type InvoiceLeaseSnapshot,
} from '../../../core/storage/invoice-lease-indexeddb.service';
import {
  OfflineSalesDeviceSettingsStorage,
  type OfflineSalesDeviceSettings,
  type PermitRefreshNotice,
} from '../../../core/storage/offline-sales-device-settings.storage';
import type { ShopTradingAuthority } from '../../billing/status/subscription-status.models';
import { SubscriptionStatusService, TradingAuthorityReadError } from '../../billing/status/subscription-status.service';
import { TillContextService } from '../../tills/services/till-context.service';
import {
  isValidLeaseLicenceEvidence,
  parseInstantNanos, verifiedInstantNanos,
  toOfflinePermitDisplaySummary,
  verifyDeliveredOfflineLicencePermit,
  type OfflineLicencePermitBinding,
  type StoredOfflineLicencePermit,
} from '../utils/offline-licence-permit';
import { decidePermitRefresh, isFreshCandidate, isNewReservation } from '../utils/offline-permit-refresh';
import { OFFLINE_PERMIT_PUBLIC_KEYS, verifyOfflinePermitSignature, type VerifiedOfflinePermit } from '../utils/offline-permit-signature';
import { OfflineIssuanceAuthorityService, storedMatchesSigned, type OfflineIssuanceInvocation } from './offline-issuance-authority.service';
import { OfflineLicencePermitService } from './offline-licence-permit.service';
import { OfflineSalesSnapshotSyncService, type PromotePermitCandidate } from './offline-sales-snapshot-sync.service';
import { SaleService } from './sale.service';

interface RefreshAttempt {
  readonly invocation: OfflineIssuanceInvocation;
  readonly previous: InvoiceLeaseSnapshot;
  readonly held: VerifiedOfflinePermit;
}

@Injectable({ providedIn: 'root' })
export class OfflinePermitRefreshService {
  private readonly auth = inject(AuthService);
  private readonly authority = inject(OfflineIssuanceAuthorityService);
  private readonly leases = inject(InvoiceLeaseIndexedDbService);
  private readonly settings = inject(OfflineSalesDeviceSettingsStorage);
  private readonly snapshotDb = inject(OfflineSalesSnapshotIndexedDbService);
  private readonly clock = inject(OfflinePermitClockIndexedDbService);
  private readonly status = inject(SubscriptionStatusService);
  private readonly sales = inject(SaleService);
  private readonly permits = inject(OfflineLicencePermitService);
  private readonly snapshots = inject(OfflineSalesSnapshotSyncService);
  private readonly pins = inject(OFFLINE_PERMIT_PUBLIC_KEYS);
  private readonly till = inject(TillContextService);

  /** True when this cycle handled the snapshot or must preserve the previous usable one. */
  // eslint-disable-next-line complexity -- Do not reorder the lease and permit refresh checks.
  async refresh(shopId: string): Promise<boolean> {
    const attempt = await underOfflineAuthorityLock(shopId, () => this.capture(shopId));
    if (!attempt || !this.current(attempt)) return false;
    let preview: ShopTradingAuthority;
    try {
      preview = await firstValueFrom(this.status.tradingAuthority(shopId));
    } catch (error) {
      this.notice(attempt, refreshFailure(error));
      return false;
    }
    if (!this.current(attempt)) return true;
    const { payload } = attempt.held;
    const now = Date.now();
    const instant = BigInt(now) * 1_000_000n;
    const tillSessionId = this.till.enabled() ? this.till.selected()?.id ?? null : null;
    const needsLease = attempt.previous.remainingCount <= 0 || payload.sessionId !== attempt.invocation.sessionId ||
      instant >= verifiedInstantNanos(payload.validUntil) || instant >= (parseInstantNanos(attempt.previous.expiresAt) ?? 0n);
    const decision = decidePermitRefresh(payload, preview, shopId, now, {
      needsLease, tillSessionId, authDeadline: this.auth.session()?.refreshTokenExpiresAt,
    });
    if (decision !== 'unverified' && !needsLease && (payload.tillSessionId !== tillSessionId ||
        await this.needsBoundSnapshot(attempt))) {
      if (this.current(attempt)) await this.snapshots.syncForShop(shopId);
      return true;
    }
    if (decision !== 'reserve') {
      this.notice(attempt, decision === 'unverified' ? 'unverified' : undefined);
      return false;
    }
    const { deviceId, fiscalYear } = attempt.previous;
    if (await this.leases.loadPendingClaim(shopId, deviceId, fiscalYear)) return true;
    if (!this.current(attempt) || !this.beginReservation(attempt)) return true;
    try {
      await this.reserveAndSync(attempt, preview.authorityVerifiedAt, needsLease);
    } catch (error) {
      this.notice(attempt, refreshFailure(error));
    }
    return true;
  }

  private async needsBoundSnapshot({ previous, held }: RefreshAttempt): Promise<boolean> {
    if (await this.snapshotDb.getUsableSnapshotId(previous.shopId) !== held.payload.snapshotId) return true;
    return !await this.clock.hasCheckpoint(held.payload, held.payload.permitId);
  }

  // eslint-disable-next-line complexity -- Capture the full lease and session under the issuance lock.
  private async capture(shopId: string): Promise<RefreshAttempt | null> {
    const invocation = this.authority.capture(shopId);
    const settings = this.settings.loadSettings(shopId);
    if (!invocation || !settings?.enabled || settings.enabledByUserId !== invocation.userId ||
        !settings.lastReservedLease || !this.canReserve(shopId) || !globalThis.navigator?.locks?.request) return null;
    const previous = await this.leases.loadLease(
      shopId,
      settings.deviceId,
      settings.lastReservedLease.fiscalYear,
      settings.lastReservedLease.leaseId,
    );
    const stored = previous?.offlinePermit;
    if (!previous || !stored || previous.shopId !== shopId || previous.deviceId !== settings.deviceId ||
        !isValidLeaseLicenceEvidence(previous.licenceEvidence) ||
        previous.leaseId !== stored.leaseId || previous.licenceEvidence.grantId !== stored.grantId ||
        previous.licenceEvidence.grantSha256 !== stored.grantSha256 || previous.deviceId !== stored.deviceId ||
        stored.shopId !== shopId || stored.userId !== invocation.userId) return null;
    const held = await verifyOfflinePermitSignature(stored.signedPermit, this.pins);
    if (!held || !storedMatchesSigned(stored, held.keyId, held.payload)) return null;
    if (previous.leaseId !== settings.lastReservedLease.leaseId) {
      // IndexedDB committed the replacement before the previous tab could publish its settings.
      if (!this.current({ previous, invocation, held }, settings.lastReservedLease.leaseId) ||
          (settings.lastOfflinePermit && stored.issuedAt <= settings.lastOfflinePermit.issuedAt)) return null;
      this.publishLease(previous, stored);
    }
    return { previous, invocation, held };
  }

  private canReserve(shopId: string): boolean {
    const role = this.auth.session()?.shops.find(shop => shop.shopId === shopId)?.role;
    return !!this.till.capability() && (role === 'Owner' || role === 'Manager') && (!this.till.enabled() || !!this.till.selected()?.id);
  }

  private current(attempt: RefreshAttempt, expectedLeaseId = attempt.previous.leaseId): boolean {
    const { previous, invocation } = attempt;
    const settings = this.settings.loadSettings(invocation.shopId);
    return this.authority.isCurrent(invocation) && readRestriction(invocation.scope) === null && this.canReserve(invocation.shopId) &&
      settings?.enabled === true && settings.deviceId === previous.deviceId &&
      settings.enabledByUserId === invocation.userId && settings.lastReservedLease?.leaseId === expectedLeaseId;
  }

  private notice(attempt: RefreshAttempt, notice: PermitRefreshNotice | undefined): void {
    if (!this.current(attempt)) return;
    const shopId = attempt.invocation.shopId;
    const saved = this.settings.loadSettings(shopId)?.permitRefreshNotice;
    if (saved === notice || (notice === undefined && saved === 'verified')) return;
    this.settings.updateSettings(shopId, current => ({ ...current, permitRefreshNotice: notice }));
  }

  /** Persist the retry before sending the POST. A lost response or tab reload may already have spent numbers. */
  private beginReservation(attempt: RefreshAttempt): boolean {
    const { shopId, leaseId } = attempt.previous;
    const retry = this.settings.loadSettings(shopId)?.permitRetry;
    const sameLease = retry?.leaseId === leaseId;
    if (sameLease && Date.now() < retry.after) return false;
    const failures = (sameLease ? retry.failures : 0) + 1;
    const delay = Math.min(30 * 60_000 * 2 ** (failures - 1), 12 * 3_600_000);
    this.settings.updateSettings(shopId, current => ({ ...current, permitRefreshNotice: 'unverified',
      permitRetry: { leaseId, failures, after: Date.now() + delay } }));
    return true;
  }

  private async reserveAndSync(attempt: RefreshAttempt, verifiedAt: string, needsLease: boolean): Promise<void> {
    const { previous, invocation } = attempt;
    const blockSize = Math.min(200, Math.max(INVOICE_LEASE_RENEWAL_THRESHOLD, previous.remainingCount));
    const next = await firstValueFrom(this.sales.reserveInvoiceLease({ deviceId: previous.deviceId, blockSize }, invocation.scope));
    if (!this.current(attempt) || !isNewReservation(previous, next)) return;
    const binding = this.permits.bindingForLease(next, previous.shopId, invocation.userId, previous.deviceId);
    if (!binding) return;
    await this.snapshots.syncForShop(previous.shopId, binding, this.promote(attempt, next, binding, verifiedAt, needsLease));
  }

  private promote(attempt: RefreshAttempt, next: InvoiceLeaseSnapshot, binding: OfflineLicencePermitBinding,
    verifiedAt: string, needsLease: boolean): PromotePermitCandidate {
    const { previous, invocation } = attempt;
    const sameTill = () => (this.till.enabled() ? this.till.selected()?.id : null) === (binding.tillSessionId ?? null);
    // eslint-disable-next-line complexity -- Keep lease replacement and snapshot promotion in one lock.
    return async (record, snapshotId, completedAt, complete) => {
      const stored = verifyDeliveredOfflineLicencePermit(record, { binding, snapshotId, snapshotCompletedAt: completedAt,
        sessionId: invocation.sessionId });
      const verified = stored && await verifyOfflinePermitSignature(stored.signedPermit, this.pins);
      if (!verified || !stored || !isFreshCandidate(attempt.held.payload, verified.payload, verifiedAt) ||
          (!needsLease && verifiedInstantNanos(stored.validUntil) <= verifiedInstantNanos(attempt.held.payload.validUntil)) ||
          verifiedInstantNanos(next.reservedAt) > verifiedInstantNanos(stored.issuedAt)) {
        if (record?.status === 'refused') this.notice(attempt, refusalNotice(record.refusalCode));
        throw new Error('Candidate permit was not freshly verified.');
      }
      const current = () => {
        const now = BigInt(Date.now()) * 1_000_000n;
        return this.current(attempt) && sameTill() && verifiedInstantNanos(stored.notBefore) <= now &&
          now < verifiedInstantNanos(stored.validUntil);
      };
      const lease = await this.leases.loadLease(previous.shopId, previous.deviceId, previous.fiscalYear);
      const claim = await this.leases.loadPendingClaim(previous.shopId, previous.deviceId, previous.fiscalYear);
      if (claim || lease?.offlinePermit?.signedPermit !== attempt.held.signedPermit || !current()) {
        throw new Error('Previous issuing authority changed.');
      }
      // A crash between databases leaves a snapshot/permit mismatch. Both issuance guards refuse it.
      await complete();
      const swapped = await this.leases.replaceVerifiedLeaseUnderLock(previous, { ...next, offlinePermit: stored }, current);
      if (!swapped || !current()) throw new Error('Candidate lease was not adopted.');
      await this.permits.establishClockEvidence(stored, invocation.sessionId);
      const adopted = await this.leases.loadLease(next.shopId, next.deviceId, next.fiscalYear);
      if (adopted?.offlinePermit?.signedPermit === stored.signedPermit && this.current(attempt)) this.publishLease(adopted, stored);
    };
  }

  private publishLease(lease: InvoiceLeaseSnapshot, stored: StoredOfflineLicencePermit): void {
    this.settings.updateSettings(lease.shopId, settings => ({ ...settings, permitRetry: undefined,
      permitRefreshNotice: 'verified', permitAuthorityVerifiedAt: stored.authorityVerifiedAt,
      lastCompleteSnapshotAt: stored.snapshotCompletedAt, lastOfflinePermit: toOfflinePermitDisplaySummary(stored),
      lastApiVerifiedAt: laterContact(settings, stored.deviceVerifiedAt),
      lastReservedLease: { leaseId: lease.leaseId, fiscalYear: lease.fiscalYear, expiresAt: lease.expiresAt,
        remainingCount: lease.remainingCount, licenceGrantId: stored.grantId } }));
  }
}

function laterContact(settings: OfflineSalesDeviceSettings, signedContact: string): string {
  const earlier = parseInstantNanos(settings.lastApiVerifiedAt);
  return settings.lastApiVerifiedAt != null && earlier !== null && earlier >= verifiedInstantNanos(signedContact)
    ? settings.lastApiVerifiedAt
    : signedContact;
}

function refusalNotice(code?: string): PermitRefreshNotice {
  if (code === 'Licence.SecuritySuspended') return 'suspended';
  return ['Licence.Expired', 'Licence.TradingRestricted', 'Licence.PendingActivation'].includes(code ?? '') ?
    'restricted' : 'unverified';
}

function refreshFailure(error: unknown): PermitRefreshNotice {
  if (error instanceof TradingAuthorityReadError) {
    if (error.failure === 'securitySuspended') return 'suspended';
    return ['expired', 'restricted', 'pending'].includes(error.failure) ? 'restricted' : 'unverified';
  }
  return refusalNotice((error as { error?: { code?: string } } | null)?.error?.code);
}
