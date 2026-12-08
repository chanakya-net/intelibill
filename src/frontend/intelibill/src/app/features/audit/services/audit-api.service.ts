import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { ListAuditEventsQuery, ListAuditEventsResponse } from '@intelibill/api';
import { map, type Observable } from 'rxjs';

import { AUDIT_ENDPOINTS, USER_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import type { AuditActorOption } from '../state/audit.models';

interface ShopMemberSummary {
  readonly userId: string;
  readonly firstName: string;
  readonly lastName: string;
  readonly email: string | null;
  readonly role: string;
}

@Injectable({ providedIn: 'root' })
export class AuditApiService {
  private readonly http = inject(HttpClient);

  listEvents(owner: ScopeOwner, query: ListAuditEventsQuery): Observable<ListAuditEventsResponse> {
    return this.http.get<ListAuditEventsResponse>(AUDIT_ENDPOINTS.events, {
      params: buildAuditHttpParams(query),
      context: scopedRequestContext(owner),
    });
  }

  listActors(owner: ScopeOwner): Observable<readonly AuditActorOption[]> {
    return this.http
      .get<readonly ShopMemberSummary[]>(USER_ENDPOINTS.list, {
        context: scopedRequestContext(owner),
      })
      .pipe(map((members) => members.map(toActorOption)));
  }
}

function buildAuditHttpParams(query: ListAuditEventsQuery): HttpParams {
  let params = new HttpParams();
  if (query.from) {
    params = params.set('from', query.from);
  }
  if (query.to) {
    params = params.set('to', query.to);
  }
  if (query.action) {
    params = params.set('action', query.action);
  }
  if (query.entityType) {
    params = params.set('entityType', query.entityType);
  }
  if (query.entityId) {
    params = params.set('entityId', query.entityId);
  }
  if (query.actorUserId) {
    params = params.set('actorUserId', query.actorUserId);
  }
  if (query.cursor) {
    params = params.set('cursor', query.cursor);
  }
  if (query.limit !== undefined) {
    params = params.set('limit', String(query.limit));
  }
  return params;
}

function toActorOption(member: ShopMemberSummary): AuditActorOption {
  const fullName = `${member.firstName ?? ''} ${member.lastName ?? ''}`.trim();
  const displayName = fullName || member.email || member.userId;
  return {
    userId: member.userId,
    displayName,
    role: member.role,
  };
}
