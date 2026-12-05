import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

/** Grants that may open the access overview; the server still decides every section on each read. */
export const reportingReaders = ['support', 'billing', 'licensing-manager', 'security-administrator'] as const;

export type ReportingPartition = 'Access' | 'Commercial' | 'Finance' | 'CoverageReview'
  | 'Restrictions' | 'Closures' | 'Devices' | 'Propagation';

export interface NextChange {
  readonly at: string | null;
  readonly causes: readonly string[];
  readonly stateAfter: string | null;
  readonly basisAfter: string | null;
}

export interface AgreementBasis {
  readonly state: string;
  readonly basis: string | null;
  readonly evidenceState: string;
  readonly termId: string | null;
  readonly timeZone: string;
  readonly startsAt: string | null;
  readonly paidThrough: string | null;
  readonly graceEndsAt: string | null;
  readonly accessEndsAt: string | null;
  readonly graceBoundary: string;
  readonly revision: SubscriptionRevision | null;
  readonly nextChange: NextChange | null;
  readonly commercial?: { readonly pricePaise: number | null; readonly currency: string | null } | null;
}

/** Source-qualified agreement revision: term identity plus its own retained change revision. */
export interface SubscriptionRevision {
  readonly source: string;
  readonly termId: string;
  readonly decisions: readonly { source: string; id: string; revision: number }[];
  readonly cancellationId?: string;
  readonly cancellationRevision?: number;
}

export interface RestrictionFact {
  readonly id: string;
  readonly scope: 'Account' | 'Shop';
  readonly shopId: string | null;
  readonly mode: string;
  readonly version: number;
  readonly recordedAt: string;
  readonly effectiveAt: string;
  readonly inForce: boolean;
}

/** `sourceVerifiedAt` is licensing's own time; `merchantAppliedAt` is the merchant's signed receipt time. */
export interface Propagation {
  readonly state: string;
  readonly delivery: string;
  readonly desiredAccountRevision: number;
  readonly desiredShopRevision: number;
  readonly sourceVerifiedAt: string;
  readonly acknowledgedAccountRevision: number | null;
  readonly acknowledgedShopRevision: number | null;
  readonly merchantAppliedAt: string | null;
  readonly attention: string | null;
  readonly enforcementActivatedAt?: string | null;
}

export interface DeviceWindow {
  readonly devices: number;
  readonly outstandingPermits: number;
  readonly knownPermitEnd: string | null;
  readonly lastContactAt: string | null;
  readonly lastSynchronizedAt: string | null;
  readonly lastPermitIssuedAt: string | null;
  readonly disconnectedQueues: 'Unknown';
}

export interface ShopAccess {
  readonly shopId: string;
  readonly shopName: string;
  /** `Unknown` when the grant may not see the agreement or closure sections and nothing visible blocks trading. */
  readonly trading: 'Allowed' | 'Blocked' | 'Unknown';
  readonly blockedBy: readonly string[];
  readonly access?: AgreementBasis;
  readonly restrictions?: readonly RestrictionFact[];
  readonly closure?: { readonly state: string; readonly closureId: string | null; readonly closedAt: string | null };
  readonly propagation?: Propagation;
  readonly devices?: DeviceWindow;
}

export interface AccessOverview {
  readonly accountId: string;
  readonly shopId: string | null;
  readonly evaluatedAt: string;
  readonly partitions: readonly ReportingPartition[];
  readonly account?: { readonly restrictions?: readonly RestrictionFact[]; readonly blocked?: boolean; readonly closedAt?: string | null };
  readonly items: readonly ShopAccess[];
  readonly nextCursor: string | null;
}

export interface TimelineItem {
  readonly family: 'Commercial' | 'Restriction' | 'Closure';
  readonly kind: string;
  readonly sourceId: string;
  readonly recordedAt: string;
  readonly effectiveAt: string | null;
  readonly endsAt: string | null;
  readonly previousEndsAt: string | null;
  readonly scope: 'Account' | 'Shop';
  readonly shopIds: readonly string[];
  readonly revisionSource: string;
  readonly revision: number | null;
  readonly termId?: string;
  readonly mode?: string;
  readonly relatedId?: string;
  readonly exceptionId?: string;
  readonly receipts?: readonly { shopId: string; affiliationId: string; state: string; appliedAt: string | null }[];
  readonly commercial?: {
    readonly orderId?: string | null;
    readonly pricePaise?: number | null;
    readonly currency?: string | null;
    readonly refundRequestId?: string | null;
  };
}

export interface AccountTimeline {
  readonly accountId: string;
  readonly evaluatedAt: string;
  readonly partitions: readonly ReportingPartition[];
  readonly items: readonly TimelineItem[];
  readonly nextCursor: string | null;
}

@Injectable({ providedIn: 'root' })
export class AccessReportingApi {
  private readonly http = inject(HttpClient);

  /** One page of shops evaluated at one instant; `after` continues the same roster or answers 409 to restart. */
  overview(account: string, shop: string | null, after: string | null = null): Observable<AccessOverview> {
    return this.http.get<AccessOverview>(`/api/admin/accounts/${encodeURIComponent(account)}/access-overview`,
      { params: { limit: 100, ...(shop ? { shop } : {}), ...(after ? { after } : {}) } });
  }

  timeline(account: string, shop: string | null, after: string | null): Observable<AccountTimeline> {
    return this.http.get<AccountTimeline>(`/api/admin/accounts/${encodeURIComponent(account)}/timeline`,
      { params: { limit: 25, ...(shop ? { shop } : {}), ...(after ? { after } : {}) } });
  }
}
