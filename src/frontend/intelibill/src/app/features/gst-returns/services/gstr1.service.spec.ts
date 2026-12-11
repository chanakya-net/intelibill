import { HttpHeaders, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { GST_RETURN_ENDPOINTS } from '../../../core/auth/auth.constants';
import type { Gstr1SummaryDto } from './gst-returns.models';
import { GST_FIGURES_HASH_HEADER, Gstr1Service } from './gstr1.service';

const SAMPLE_HASH = 'b'.repeat(64);

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Gstr1Service', () => {
  let service: Gstr1Service;
  let httpMock: HttpTestingController;

  function createSut() {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(Gstr1Service);
    httpMock = TestBed.inject(HttpTestingController);
  }

  beforeEach(() => {
    createSut();
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('fetches GSTR-1 summary for the requested return type and period', async () => {
    const summary: Gstr1SummaryDto = {
      returnType: 'Gstr1',
      periodKind: 'Month',
      period: '2026-10',
      periodStart: '2026-10-01',
      periodEnd: '2026-10-31',
      fp: '102026',
      gstin: '29ABCDE1234F1Z5',
      filingFrequency: 'Monthly',
      status: 'Open',
      preparedAt: null,
      preparedHash: null,
      filedAt: null,
      filedOn: null,
      arn: null,
      figuresHash: SAMPLE_HASH,
      isDraft: false,
      carriedForwardCount: 0,
      unprojectedSalesCount: 0,
      totals: { taxableValue: 1000, igst: 180, cgst: 0, sgstUtgst: 0, cess: 0, documentCount: 2 },
      sectionCounts: { b2b: 1, b2cl: 0, b2cs: 1, cdnr: 0, cdnur: 0, exemp: 0, hsnB2b: 1, hsnB2c: 1, docs: 1 },
      sections: { b2b: [], b2cl: [], b2cs: [], cdnr: [], cdnur: [], exemp: [], hsnB2b: [], hsnB2c: [], docs: [] },
      checklist: [],
    };

    const promise = firstValueFrom(service.getSummary('gstr1', '2026-10'));
    const req = httpMock.expectOne(GST_RETURN_ENDPOINTS.gstr1Summary('gstr1', '2026-10'));
    expect(req.request.method).toBe('GET');
    req.flush(summary);

    await expect(promise).resolves.toEqual(summary);
  });

  it('downloads export blob and reads X-Gst-Figures-Hash and Content-Disposition filename', async () => {
    const promise = firstValueFrom(service.exportReport('gstr1', '2026-10', 'json'));
    const req = httpMock.expectOne(`${GST_RETURN_ENDPOINTS.gstr1Export('gstr1', '2026-10')}?format=json`);
    expect(req.request.method).toBe('GET');
    expect(req.request.responseType).toBe('blob');

    const payload = new Blob(['{"gstin":"29ABCDE1234F1Z5"}'], { type: 'application/json' });
    req.flush(payload, {
      headers: new HttpHeaders({
        'Content-Disposition': 'attachment; filename="GSTR1_29ABCDE1234F1Z5_102026.json"',
        [GST_FIGURES_HASH_HEADER]: SAMPLE_HASH,
      }),
    });

    const result = await promise;
    expect(result.filename).toBe('GSTR1_29ABCDE1234F1Z5_102026.json');
    expect(result.figuresHash).toBe(SAMPLE_HASH);
    expect(result.blob.size).toBe(payload.size);
  });

  it('falls back to a generated filename when Content-Disposition is absent', async () => {
    const promise = firstValueFrom(service.exportReport('iff', '2026-10', 'xlsx'));
    const req = httpMock.expectOne(`${GST_RETURN_ENDPOINTS.gstr1Export('iff', '2026-10')}?format=xlsx`);
    req.flush(new Blob(['xlsx-data']), { headers: new HttpHeaders() });

    const result = await promise;
    expect(result.filename).toBe('IFF_2026-10.xlsx');
    expect(result.figuresHash).toBeNull();
  });

  it('queries outward ledger gaps and triggers owner backfill', async () => {
    const gapsPromise = firstValueFrom(service.getOutwardLedgerGaps('2026-10', '2026-10'));
    const gapsReq = httpMock.expectOne(`${GST_RETURN_ENDPOINTS.outwardLedgerGaps}?from=2026-10&to=2026-10`);
    gapsReq.flush({ undocumented: [], unprojectedSales: 3 });
    await expect(gapsPromise).resolves.toEqual({ undocumented: [], unprojectedSales: 3 });

    const backfillPromise = firstValueFrom(service.backfillOutwardLedger());
    const backfillReq = httpMock.expectOne(GST_RETURN_ENDPOINTS.outwardLedgerBackfill);
    expect(backfillReq.request.method).toBe('POST');
    backfillReq.flush({ salesProjected: 3, linesWritten: 9, moreRemaining: false });
    await expect(backfillPromise).resolves.toEqual({
      salesProjected: 3,
      linesWritten: 9,
      moreRemaining: false,
    });
  });
});
