import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

import { API_BASE_URL } from '../../../core/auth/auth.constants';
import type { BillingAccount, BillingAccountRole } from '../services/billing-account.models';

export interface BillingInvitation {
  readonly invitationId: string;
  readonly accountId: string;
  readonly accountName: string;
  readonly revision: number;
  readonly expiresAt: string;
}

export interface BillingMember {
  readonly memberId: string;
  readonly reference: string;
  readonly displayName: string | null;
  readonly role: BillingAccountRole;
  readonly isCurrent: boolean;
  readonly revision: number;
}

export function billingMemberLabel(member: BillingMember): string {
  return [member.displayName, member.reference].filter(Boolean).join(' · ');
}

export interface BillingRoster {
  readonly accountName: string;
  readonly members: readonly BillingMember[];
  readonly ownerRevision: number | null;
  readonly nextCursor: string | null;
}

export interface IssueInvitation {
  readonly operationKey: string;
  readonly expectedOwnerRevision: number;
  readonly recipientKind: 'email' | 'phone';
  readonly recipient: string;
}

export interface RemoveManager {
  readonly operationKey: string;
  readonly expectedVersion: number;
  readonly reason: string;
}

const billing = `${API_BASE_URL}/billing`;

@Injectable({ providedIn: 'root' })
export class BillingMembersService {
  private readonly http = inject(HttpClient);

  inbox(after?: string) {
    return this.http.get<{ invitations: readonly BillingInvitation[]; nextCursor: string | null }>(
      `${billing}/invitations`, { params: after ? { after } : {} },
    );
  }

  roster(accountId: string, after?: string) {
    return this.http.get<BillingRoster>(
      `${billing}/accounts/${encodeURIComponent(accountId)}/members`, { params: after ? { after } : {} },
    );
  }

  issue(accountId: string, invitation: IssueInvitation) {
    return this.http.post<{ operationKey: string }>(
      `${billing}/accounts/${encodeURIComponent(accountId)}/invitations`, invitation,
    );
  }

  remove(accountId: string, memberId: string, request: RemoveManager) {
    return this.http.post(
      `${billing}/accounts/${encodeURIComponent(accountId)}/members/${encodeURIComponent(memberId)}/remove`, request,
    );
  }

  editName(accountId: string, displayName: string | null) {
    return this.http.post<BillingMember>(
      `${billing}/accounts/${encodeURIComponent(accountId)}/members/me/name`, { displayName },
    );
  }

  lookup(accountId: string, recipientKind: 'email' | 'phone', recipient: string) {
    return this.http.post<{ readonly member: BillingMember | null }>(
      `${billing}/accounts/${encodeURIComponent(accountId)}/members/lookup`, { recipientKind, recipient },
    );
  }

  accept(invitation: BillingInvitation, displayName: string | null) {
    return this.http.post<BillingAccount>(
      `${billing}/invitations/${encodeURIComponent(invitation.invitationId)}/accept`,
      { expectedInvitationRevision: invitation.revision, displayName },
    );
  }
}
