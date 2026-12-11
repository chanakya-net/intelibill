import { HttpHeaders, HttpResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { CreateExportJobRequest, ExportJobDto } from '@intelibill/api';
import { afterEach, describe, expect, it } from 'vitest';

import { API_BASE_URL } from '../auth/auth.constants';
import { REQUEST_SCOPE } from '../context/scoped-request';
import { ExportJobsService } from './export-jobs.service';
import { requiredValue } from '../../../../tests/helpers/required-value';

const OWNER = { userId: 'user-1', shopId: 'shop-1' } as const;

const SAMPLE_JOB: ExportJobDto = {
  id: 'job-1',
  shopId: 'shop-1',
  kind: 'Sales',
  state: 'Completed',
  operationKey: 'op-1',
  parameters: { format: 'xlsx', level: 'summary' },
  requestedBy: 'user-1',
  createdAt: '2026-12-08T10:00:00Z',
  startedAt: '2026-12-08T10:00:01Z',
  completedAt: '2026-12-08T10:00:03Z',
  expiresAt: '2026-12-09T10:00:03Z',
  fileName: 'sales-2026-12.xlsx',
  contentType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
  sizeBytes: 4096,
  contentSha256: 'abc123',
  resultMetadata: null,
  errorCode: null,
  errorMessage: null,
  canDownload: true,
};

function createSut() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), ExportJobsService],
  });
  return {
    service: TestBed.inject(ExportJobsService),
    http: TestBed.inject(HttpTestingController),
  };
}

describe('ExportJobsService', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
  });

  it('lists export jobs with scoped request context and query params', () => {
    const { service, http } = createSut();
    let result: unknown;

    service.list(OWNER, { limit: 10, cursor: 'c-1', state: 'Completed', kind: 'Sales' }).subscribe((res) => {
      result = res;
    });

    const req = http.expectOne(
      `${API_BASE_URL}/exports/jobs?limit=10&cursor=c-1&state=Completed&kind=Sales`,
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.context.get(REQUEST_SCOPE)).toEqual(OWNER);
    req.flush({ items: [SAMPLE_JOB], nextCursor: null });

    expect(result).toEqual({ items: [SAMPLE_JOB], nextCursor: null });
  });

  it('creates an export job with operationKey and scoped context', () => {
    const { service, http } = createSut();
    const payload: CreateExportJobRequest = {
      operationKey: 'op-sales-1',
      kind: 'Sales',
      parameters: { format: 'xlsx', level: 'summary', startDate: '2026-12-01', endDate: '2026-12-08' },
    };

    service.create(OWNER, payload).subscribe();

    const req = http.expectOne(`${API_BASE_URL}/exports/jobs`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(payload);
    expect(req.request.context.get(REQUEST_SCOPE)).toEqual(OWNER);
    req.flush(SAMPLE_JOB, { status: 202, statusText: 'Accepted' });
  });

  it('downloads export file as blob with scoped context and extracts filename', () => {
    const { service, http } = createSut();
    let response: HttpResponse<Blob> | undefined;

    service.downloadFile(OWNER, 'job-1').subscribe((res) => {
      response = res;
    });

    const req = http.expectOne(`${API_BASE_URL}/exports/jobs/job-1/file`);
    expect(req.request.method).toBe('GET');
    expect(req.request.responseType).toBe('blob');
    expect(req.request.context.get(REQUEST_SCOPE)).toEqual(OWNER);

    const blob = new Blob(['data']);
    req.flush(blob, {
      headers: new HttpHeaders({ 'Content-Disposition': 'attachment; filename="sales-report.xlsx"' }),
    });

    expect(response?.body).toBe(blob);
    expect(service.extractFilename(requiredValue(response), 'fallback.xlsx')).toBe('sales-report.xlsx');
  });

  it('falls back to job filename when Content-Disposition header is absent', () => {
    const { service } = createSut();
    const response = new HttpResponse<Blob>({ body: new Blob(['data']) });

    expect(service.extractFilename(response, 'gstr1-2026-10.json')).toBe('gstr1-2026-10.json');
    expect(service.extractFilename(response, null)).toBe('export-file');
  });
});
