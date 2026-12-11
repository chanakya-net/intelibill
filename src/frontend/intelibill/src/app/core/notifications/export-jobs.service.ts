import { type HttpResponse, HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type {
  CreateExportJobRequest,
  ExportJobDto,
  ExportJobListQuery,
  ExportJobListResponse,
} from '@intelibill/api';
import type { Observable } from 'rxjs';

import { EXPORT_ENDPOINTS } from '../auth/auth.constants';
import { scopedRequestContext } from '../context/scoped-request';
import type { ScopeOwner } from '../context/shop-scope';

const DEFAULT_LIST_LIMIT = 25;

@Injectable({ providedIn: 'root' })
export class ExportJobsService {
  private readonly http = inject(HttpClient);

  list(owner: ScopeOwner, query: ExportJobListQuery = {}): Observable<ExportJobListResponse> {
    let params = new HttpParams().set('limit', String(query.limit ?? DEFAULT_LIST_LIMIT));
    if (query.cursor) {
      params = params.set('cursor', query.cursor);
    }
    if (query.state) {
      params = params.set('state', query.state);
    }
    if (query.kind) {
      params = params.set('kind', query.kind);
    }

    return this.http.get<ExportJobListResponse>(EXPORT_ENDPOINTS.jobs, {
      params,
      context: scopedRequestContext(owner),
    });
  }

  get(owner: ScopeOwner, id: string): Observable<ExportJobDto> {
    return this.http.get<ExportJobDto>(EXPORT_ENDPOINTS.job(id), {
      context: scopedRequestContext(owner),
    });
  }

  create(owner: ScopeOwner, request: CreateExportJobRequest): Observable<ExportJobDto> {
    return this.http.post<ExportJobDto>(EXPORT_ENDPOINTS.jobs, request, {
      context: scopedRequestContext(owner),
    });
  }

  downloadFile(owner: ScopeOwner, id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(EXPORT_ENDPOINTS.jobFile(id), {
      responseType: 'blob',
      observe: 'response',
      context: scopedRequestContext(owner),
    });
  }

  extractFilename(response: HttpResponse<Blob>, fallback?: string | null): string {
    const disposition = response.headers.get('Content-Disposition');
    if (disposition) {
      const match = /filename\*=UTF-8''([^;]+)|filename=([^;]+)/i.exec(disposition);
      const raw = match?.[1]
        ? decodeURIComponent(match[1])
        : match?.[2]?.trim().replace(/^["']|["']$/g, '');
      if (raw) {
        return raw;
      }
    }

    const trimmed = fallback?.trim();
    return trimmed && trimmed.length > 0 ? trimmed : 'export-file';
  }
}
