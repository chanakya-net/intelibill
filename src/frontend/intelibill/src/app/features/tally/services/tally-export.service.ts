import { type HttpResponse, HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { defer, finalize, map, type Observable } from 'rxjs';

import { EXPORT_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import type {
  TallyBatchRequest,
  TallyDownload,
  TallyExportRange,
  TallyGeneratedDownload,
  TallyHistoryPage,
} from '../models/tally.models';

@Injectable({ providedIn: 'root' })
export class TallyExportService {
  private readonly http = inject(HttpClient);
  private readonly shop = inject(ShopContextService);

  exportFile(owner: ScopeOwner, request: TallyExportRange): Observable<TallyGeneratedDownload> {
    return this.http.get(EXPORT_ENDPOINTS.tally, {
      context: scopedRequestContext(owner),
      params: { ...request },
      observe: 'response',
      responseType: 'blob',
    }).pipe(map(response => generatedDownload(response, `tally-${request.from}-${request.to}`)));
  }

  createBatch(owner: ScopeOwner, request: TallyBatchRequest): Observable<TallyGeneratedDownload> {
    return defer(() => {
      const lease = this.shop.beginMutation();
      return this.http.post(EXPORT_ENDPOINTS.tallyBatches, request, {
        context: scopedRequestContext(owner),
        observe: 'response',
        responseType: 'blob',
      }).pipe(
        map(response => generatedDownload(response, `tally-${request.from}-${request.to}`)),
        finalize(() => lease.release()),
      );
    });
  }

  history(owner: ScopeOwner, cursor: string | null): Observable<TallyHistoryPage> {
    let params = new HttpParams().set('pageSize', 20);
    if (cursor !== null) params = params.set('cursor', cursor);
    return this.http.get<TallyHistoryPage>(EXPORT_ENDPOINTS.tallyBatches, { context: scopedRequestContext(owner), params });
  }

  batchFile(owner: ScopeOwner, id: string, fileName: string): Observable<TallyDownload> {
    return this.http.get(EXPORT_ENDPOINTS.tallyBatchFile(id), {
      context: scopedRequestContext(owner),
      observe: 'response',
      responseType: 'blob',
    }).pipe(map(response => toDownload(response, fileName)));
  }

  openingBalances(owner: ScopeOwner, asOf: string): Observable<TallyGeneratedDownload> {
    return defer(() => {
      const lease = this.shop.beginMutation();
      // A POST because the export records a batch; the date stays a query parameter and there is no body.
      return this.http.post(EXPORT_ENDPOINTS.tallyOpeningBalances, null, {
        context: scopedRequestContext(owner),
        params: { asOf },
        observe: 'response',
        responseType: 'blob',
      }).pipe(
        map(response => generatedDownload(response, `tally-opening-balances-${asOf}`)),
        finalize(() => lease.release()),
      );
    });
  }
}

function generatedDownload(response: HttpResponse<Blob>, fallbackBase: string): TallyGeneratedDownload {
  const extension = response.body?.type === 'application/zip' ? 'zip' : 'xml';
  return {
    ...toDownload(response, `${fallbackBase}.${extension}`),
    batchId: response.headers.get('X-Tally-Batch-Id'),
    masterCount: countHeader(response, 'X-Tally-Master-Count'),
    voucherCount: countHeader(response, 'X-Tally-Voucher-Count'),
    alterCount: countHeader(response, 'X-Tally-Alter-Count'),
    cancelCount: countHeader(response, 'X-Tally-Cancel-Count'),
  };
}

function toDownload(response: HttpResponse<Blob>, fallback: string): TallyDownload {
  if (!response.body) throw new Error('Tally file response has no body.');
  return {
    blob: response.body,
    fileName: dispositionFileName(response.headers.get('Content-Disposition')) ?? fallback,
  };
}

function dispositionFileName(header: string | null): string | undefined {
  if (!header) return undefined;
  const encoded = /(?:^|;)\s*filename\*=UTF-8''([^;]+)/i.exec(header)?.[1]?.trim();
  if (encoded) {
    try {
      return decodeURIComponent(encoded);
    } catch {
      // A plain filename can still be provided when the encoded parameter is malformed.
    }
  }
  const plain = /(?:^|;)\s*filename=(?:"([^"]+)"|([^;]+))/i.exec(header);
  return plain?.[1] ?? plain?.[2]?.trim();
}

function countHeader(response: HttpResponse<Blob>, name: string): number {
  const count = Number(response.headers.get(name));
  return Number.isSafeInteger(count) && count >= 0 ? count : 0;
}
