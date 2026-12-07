import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import type { CaseActionRequest, CaseDetail, ExportKind, Match, MatchCase, Page, Query, StatementImport, Summary } from './gstr2b.models';

const URL = `${API_BASE_URL}/gst-returns/gstr2b`;

@Injectable({ providedIn: 'root' })
export class Gstr2bApi {
  private readonly http = inject(HttpClient);

  summary(scope: ScopeOwner, period: string) {
    return this.get<Summary>(scope, 'summary', period);
  }

  imports(scope: ScopeOwner, period: string) {
    return this.get<readonly StatementImport[]>(scope, 'imports', period);
  }

  matches(scope: ScopeOwner, period: string, query: Query) {
    return this.get<Page<Match>>(scope, 'matches', period, query);
  }

  cases(scope: ScopeOwner, period: string, query: Query) {
    return this.get<Page<MatchCase>>(scope, 'cases', period, query);
  }

  caseDetail(scope: ScopeOwner, id: string) {
    return this.http.get<CaseDetail>(`${URL}/cases/${encodeURIComponent(id)}`, { context: scopedRequestContext(scope) });
  }

  upload(scope: ScopeOwner, body: string) {
    return this.http.post<StatementImport>(`${URL}/imports`, body, {
      headers: new HttpHeaders({ 'Content-Type': 'application/json' }),
      context: scopedRequestContext(scope),
    });
  }

  rematch(scope: ScopeOwner, period: string, operationId: string) {
    return this.http.post<StatementImport>(`${URL}/${encodeURIComponent(period)}/rematch`, { operationId }, {
      context: scopedRequestContext(scope),
    });
  }

  caseAction(scope: ScopeOwner, id: string, request: CaseActionRequest, operationId: string) {
    return this.http.post<MatchCase>(`${URL}/cases/${encodeURIComponent(id)}/actions`, { ...request, operationId }, {
      context: scopedRequestContext(scope),
    });
  }

  export(scope: ScopeOwner, period: string, kind: ExportKind) {
    return this.http.get(`${URL}/export`, {
      params: { period, kind, format: 'xlsx' },
      context: scopedRequestContext(scope),
      responseType: 'blob',
    });
  }

  private get<T>(scope: ScopeOwner, segment: string, period: string, query?: Query) {
    let params = new HttpParams().set('period', period);
    for (const [key, value] of Object.entries(query ?? {})) {
      if (value !== undefined && value !== '') params = params.set(key, value);
    }
    return this.http.get<T>(`${URL}/${segment}`, { params, context: scopedRequestContext(scope) });
  }
}
