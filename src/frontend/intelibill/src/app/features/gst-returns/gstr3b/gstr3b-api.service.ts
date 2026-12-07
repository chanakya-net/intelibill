import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import type { Gstr3bAdjustmentInput, Gstr3bExportFormat, Gstr3bView, Gstr3bWorksheet } from './gstr3b.models';

const URL = `${API_BASE_URL}/gst-returns/gstr3b`;

@Injectable({ providedIn: 'root' })
export class Gstr3bApi {
  private readonly http = inject(HttpClient);

  worksheet(scope: ScopeOwner, period: string) {
    return this.http.get<Gstr3bWorksheet>(URL, { params: { period }, context: scopedRequestContext(scope) });
  }

  export(scope: ScopeOwner, period: string, view: Exclude<Gstr3bView, 'prepared'>, format: Gstr3bExportFormat) {
    return this.http.get(`${URL}/export`, {
      params: { period, format, view }, responseType: 'blob', context: scopedRequestContext(scope),
    });
  }

  record(scope: ScopeOwner, period: string, operationId: string, input: Gstr3bAdjustmentInput) {
    return this.http.post(`${URL}/${encodeURIComponent(period)}/adjustments`, { operationId, ...input }, {
      context: scopedRequestContext(scope),
    });
  }

  reverse(scope: ScopeOwner, id: string, operationId: string, reason: string) {
    return this.http.post(`${URL}/adjustments/${encodeURIComponent(id)}/reverse`, { operationId, reason }, {
      context: scopedRequestContext(scope),
    });
  }
}
