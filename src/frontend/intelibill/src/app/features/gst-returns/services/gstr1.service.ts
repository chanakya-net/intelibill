import { type HttpResponse, HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { type Observable, map } from 'rxjs';

import { GST_RETURN_ENDPOINTS } from '../../../core/auth/auth.constants';
import type {
  GstOutwardBackfillResultDto,
  GstOutwardLedgerGapsDto,
  Gstr1ExportFormat,
  Gstr1ReturnSlug,
  Gstr1SummaryDto,
} from './gst-returns.models';

export const GST_FIGURES_HASH_HEADER = 'X-Gst-Figures-Hash';

export interface Gstr1ExportDownloadResult {
  readonly blob: Blob;
  readonly filename: string;
  readonly figuresHash: string | null;
}

@Injectable({ providedIn: 'root' })
export class Gstr1Service {
  private readonly http = inject(HttpClient);

  getSummary(returnType: Gstr1ReturnSlug, period: string): Observable<Gstr1SummaryDto> {
    return this.http.get<Gstr1SummaryDto>(
      GST_RETURN_ENDPOINTS.gstr1Summary(returnType, period),
    );
  }

  exportReport(
    returnType: Gstr1ReturnSlug,
    period: string,
    format: Gstr1ExportFormat,
  ): Observable<Gstr1ExportDownloadResult> {
    const params = new HttpParams().set('format', format);
    return this.http
      .get(GST_RETURN_ENDPOINTS.gstr1Export(returnType, period), {
        params,
        responseType: 'blob',
        observe: 'response',
      })
      .pipe(
        map((response: HttpResponse<Blob>) => {
          const blob = response.body;
          if (!blob) {
            throw new Error('Export response body is empty.');
          }
          const fallbackPrefix = `${returnType.toUpperCase()}_${period}`;
          const filename = this.extractFilename(response, fallbackPrefix, format);
          const figuresHash = response.headers.get(GST_FIGURES_HASH_HEADER);
          return { blob, filename, figuresHash };
        }),
      );
  }

  getOutwardLedgerGaps(from: string, to: string): Observable<GstOutwardLedgerGapsDto> {
    const params = new HttpParams().set('from', from).set('to', to);
    return this.http.get<GstOutwardLedgerGapsDto>(GST_RETURN_ENDPOINTS.outwardLedgerGaps, {
      params,
    });
  }

  backfillOutwardLedger(): Observable<GstOutwardBackfillResultDto> {
    return this.http.post<GstOutwardBackfillResultDto>(
      GST_RETURN_ENDPOINTS.outwardLedgerBackfill,
      {},
    );
  }

  extractFilename(
    response: HttpResponse<Blob>,
    fallbackPrefix: string,
    format: Gstr1ExportFormat,
  ): string {
    const contentDisposition = response.headers.get('Content-Disposition');
    if (contentDisposition) {
      const match = /filename\*=UTF-8''([^;]+)|filename=([^;]+)/.exec(contentDisposition);
      if (match) {
        const rawName = match[1]
          ? decodeURIComponent(match[1])
          : match[2]?.trim().replace(/^["']|["']$/g, '');
        if (rawName) {
          return rawName;
        }
      }
    }
    return `${fallbackPrefix}.${format}`;
  }

  triggerDownload(blob: Blob, filename: string): void {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  }
}
