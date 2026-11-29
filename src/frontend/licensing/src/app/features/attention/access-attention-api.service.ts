import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import type { ResolutionRouteTarget } from './finance-attention-api.service';

export type AccessAttentionKind =
  | 'EndingException'
  | 'PendingCapacity'
  | 'StaleAcknowledgement'
  | 'DeliveryDeadLetter'
  | 'ReviewedRecovery';

export type AccessAttentionActionKind =
  | 'ManageComplimentaryGrant'
  | 'ManageTrialExtension'
  | 'ReviewCoverageException'
  | 'ReviewCoverageTransfer'
  | 'InspectCapacity'
  | 'ReviewUnmatchedMoney'
  | 'InspectRestriction'
  | 'InspectShopTimeline'
  | 'ReviewAdminRecovery';

export interface AccessAttentionSelection {
  readonly accountId: string | null;
  readonly kind: AccessAttentionKind | null;
  readonly itemId: string | null;
  readonly endingWithinMinutes: number | null;
  readonly ackAgeMinutes: number | null;
}

export interface AccessAttentionCounts {
  readonly total: number;
  readonly endingException: number;
  readonly pendingCapacity: number;
  readonly staleAcknowledgement: number;
  readonly deliveryDeadLetter: number;
  readonly reviewedRecovery: number;
}

export interface AccessAttentionFreshness {
  readonly savedState: string;
  readonly savedAccountRevision: number | null;
  readonly savedShopRevision: number | null;
  readonly savedAt: string | null;
  readonly appliedAccountRevision: number | null;
  readonly appliedShopRevision: number | null;
  readonly merchantAppliedAt: string | null;
}

export interface AccessAttentionDelivery {
  readonly eventId: string;
  readonly messageKind: string;
  readonly outboxStatus: string;
  readonly failureCode: string | null;
  readonly attempts: number;
  readonly generation: number | null;
}

export interface AccessAttentionPermit {
  readonly observationState: 'Observed' | 'Unavailable';
  readonly devices: number;
  readonly outstandingPermits: number;
  readonly knownPermitEnd: string | null;
  readonly lastContactAt: string | null;
  readonly lastSynchronizedAt: string | null;
  readonly lastPermitIssuedAt: string | null;
  readonly authorityVerifiedAt: string | null;
  readonly accountRevision: number | null;
  readonly shopRevision: number | null;
  readonly disconnectedQueues: string;
}

export interface AccessAttentionRecovery {
  readonly reason: string;
  readonly verification: string;
  readonly startedAt: string;
  readonly expiresAt: string;
}

export interface AccessAttentionAction {
  readonly kind: AccessAttentionActionKind;
  readonly accountId: string | null;
  readonly shopId: string | null;
  readonly termId: string | null;
  readonly exceptionId: string | null;
  readonly transferId: string | null;
  readonly caseId: string | null;
  readonly recoveryId: string | null;
  readonly focus: string | null;
}

export interface AccessAttentionItem {
  readonly itemKind: AccessAttentionKind;
  readonly subKind: string;
  readonly itemId: string;
  readonly accountId: string | null;
  readonly shopId: string | null;
  readonly affiliationId: string | null;
  readonly termId: string | null;
  readonly affectedShopCount: number;
  readonly sourceAt: string;
  readonly expiresAt: string | null;
  readonly status: string;
  readonly detail: string | null;
  readonly actorGuidance: string | null;
  readonly freshness: AccessAttentionFreshness | null;
  readonly delivery: AccessAttentionDelivery | null;
  readonly permit: AccessAttentionPermit | null;
  readonly recovery: AccessAttentionRecovery | null;
  readonly action: AccessAttentionAction;
}

export interface AccessAttentionResponse {
  readonly schemaVersion: 1;
  readonly scope: 'Provider' | 'Account';
  readonly evaluatedAt: string;
  readonly allowedKinds: readonly AccessAttentionKind[];
  readonly selection: AccessAttentionSelection;
  readonly counts: AccessAttentionCounts;
  readonly items: readonly AccessAttentionItem[];
  readonly nextCursor: string | null;
}

export interface AccessAttentionFilter {
  readonly accountId: string | null;
  readonly kind: AccessAttentionKind | null;
  readonly itemId?: string | null;
  readonly endingWithinMinutes: number | null;
  readonly ackAgeMinutes: number | null;
}

export const accessAttentionKinds: readonly AccessAttentionKind[] = [
  'EndingException',
  'PendingCapacity',
  'StaleAcknowledgement',
  'DeliveryDeadLetter',
  'ReviewedRecovery',
];

export const accessAttentionReaders: readonly string[] = [
  'support',
  'billing',
  'licensing-manager',
  'security-administrator',
  'admin.recovery.review',
];

/** Mirrors backend role visibility for client-side filter controls; the server re-checks live authority. */
export function allowedAccessKinds(capabilities: readonly string[]): AccessAttentionKind[] {
  const has = (grant: string) => capabilities.includes(grant);
  const kinds: AccessAttentionKind[] = [];
  if (has('licensing-manager')) {
    kinds.push('EndingException');
  }

  if (has('billing') || has('licensing-manager')) {
    kinds.push('PendingCapacity');
  }

  if (has('support') || has('billing') || has('licensing-manager') || has('security-administrator')) {
    kinds.push('StaleAcknowledgement', 'DeliveryDeadLetter');
  }

  if (has('admin.recovery.review')) {
    kinds.push('ReviewedRecovery');
  }

  return kinds;
}

/**
 * Maps a typed backend action reference locally to its existing authorized admin route without accepting raw URLs
 * or duplicating mutations. Shop parameters on restrictions are included strictly for shop-scoped decisions.
 * Account-page links carry the item kind so the destination revalidates the same item family.
 */
export function accessResolutionLink(
  action: AccessAttentionAction,
  itemId: string,
  itemKind: AccessAttentionKind,
): ResolutionRouteTarget {
  switch (action.kind) {
    case 'ManageComplimentaryGrant':
      return {
        commands: ['/accounts'],
        queryParams: buildParams({
          account: action.accountId,
          focus: 'grant',
          term: action.termId,
          item: itemId,
          kind: itemKind,
        }),
      };
    case 'ManageTrialExtension':
      return {
        commands: ['/accounts'],
        queryParams: buildParams({
          account: action.accountId,
          focus: 'trial',
          term: action.termId,
          shop: action.shopId,
          item: itemId,
          kind: itemKind,
        }),
      };
    case 'ReviewCoverageException':
      return {
        commands: ['/accounts', action.accountId ?? '', 'coverage-exceptions'],
        queryParams: buildParams({ exception: action.exceptionId }),
      };
    case 'ReviewCoverageTransfer':
      return {
        commands: ['/accounts', action.accountId ?? '', 'coverage-transfers'],
        queryParams: buildParams({ transfer: action.transferId }),
      };
    case 'InspectCapacity':
      return {
        commands: ['/accounts'],
        queryParams: buildParams({
          account: action.accountId,
          focus: 'capacity',
          term: action.termId,
          item: itemId,
          kind: itemKind,
        }),
      };
    case 'ReviewUnmatchedMoney':
      return {
        commands: ['/payments/review'],
        queryParams: buildParams({ account: action.accountId, case: action.caseId }),
      };
    case 'InspectRestriction':
      return {
        commands: ['/restrictions'],
        queryParams: buildParams({ account: action.accountId, shop: action.shopId }),
      };
    case 'InspectShopTimeline':
      return {
        commands: ['/accounts', action.accountId ?? '', 'timeline'],
        queryParams: buildParams({ shop: action.shopId }),
      };
    case 'ReviewAdminRecovery':
      return {
        commands: ['/security/recovery'],
        queryParams: buildParams({ recovery: action.recoveryId ?? itemId }),
      };
  }
}

function buildParams(entries: Readonly<Record<string, string | null | undefined>>): Record<string, string> {
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(entries)) {
    if (value) {
      result[key] = value;
    }
  }

  return result;
}

const maxWindowMinutes = 525_600;

export function parseAccessWindow(raw: string): number | null | 'invalid' {
  const trimmed = raw.trim();
  if (trimmed === '') {
    return null;
  }

  if (!/^\d+$/.test(trimmed)) {
    return 'invalid';
  }

  const parsed = Number.parseInt(trimmed, 10);
  return parsed >= 0 && parsed <= maxWindowMinutes ? parsed : 'invalid';
}

export function accessAttentionCount(kind: AccessAttentionKind, page: AccessAttentionResponse): number {
  switch (kind) {
    case 'EndingException':
      return page.counts.endingException;
    case 'PendingCapacity':
      return page.counts.pendingCapacity;
    case 'StaleAcknowledgement':
      return page.counts.staleAcknowledgement;
    case 'DeliveryDeadLetter':
      return page.counts.deliveryDeadLetter;
    case 'ReviewedRecovery':
      return page.counts.reviewedRecovery;
  }
}

@Injectable({ providedIn: 'root' })
export class AccessAttentionApi {
  private readonly http = inject(HttpClient);

  /** Read-only paged snapshot of role-filtered access and delivery attention items. */
  read(filter: AccessAttentionFilter, after: string | null): Observable<AccessAttentionResponse> {
    const params: Record<string, string | number> = { limit: 25 };
    if (filter.accountId) {
      params['accountId'] = filter.accountId;
    }

    if (filter.kind) {
      params['kind'] = filter.kind;
    }

    if (filter.itemId) {
      params['itemId'] = filter.itemId;
    }

    if (filter.endingWithinMinutes !== null) {
      params['endingWithinMinutes'] = filter.endingWithinMinutes;
    }

    if (filter.ackAgeMinutes !== null) {
      params['ackAgeMinutes'] = filter.ackAgeMinutes;
    }

    if (after) {
      params['after'] = after;
    }

    return this.http.get<AccessAttentionResponse>('/api/admin/attention/access', { params });
  }

  /** Re-reads one exact linked item under live authority on an existing destination page. */
  readItem(
    kind: AccessAttentionKind,
    itemId: string,
    accountId: string | null = null,
  ): Observable<AccessAttentionResponse> {
    return this.read(
      {
        accountId,
        kind,
        itemId,
        endingWithinMinutes: null,
        ackAgeMinutes: null,
      },
      null,
    );
  }
}
