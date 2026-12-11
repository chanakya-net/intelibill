import { HttpHeaders, HttpResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, it, expect, afterEach, vi } from 'vitest';

import { EXPORT_ENDPOINTS } from '../../../core/auth/auth.constants';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import type { ProfitLossExportParams, SalesExportParams } from './sales-export.service';
import { SalesExportService } from './sales-export.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SalesExportService', () => {
  function setup(): { service: SalesExportService; http: HttpTestingController } {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    return {
      service: TestBed.inject(SalesExportService),
      http: TestBed.inject(HttpTestingController),
    };
  }

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('exportSales', () => {
    it('sends GET request with all query parameters', () => {
      const { service, http } = setup();
      const params: SalesExportParams = {
        format: 'xlsx',
        level: 'summary',
        startDate: '2026-04-13',
        endDate: '2026-05-13',
      };

      service.exportSales(params).subscribe();

      const req = http.expectOne((request) => {
        return (
          request.url === EXPORT_ENDPOINTS.sales &&
          request.params.get('format') === 'xlsx' &&
          request.params.get('level') === 'summary' &&
          request.params.get('startDate') === '2026-04-13' &&
          request.params.get('endDate') === '2026-05-13'
        );
      });

      expect(req.request.method).toBe('GET');
      req.flush(new Blob());
      http.verify();
    });

    it('requests blob response type', () => {
      const { service, http } = setup();
      const params: SalesExportParams = {
        format: 'pdf',
        level: 'lineItems',
        startDate: '2026-04-13',
        endDate: '2026-05-13',
      };

      service.exportSales(params).subscribe();

      const req = http.expectOne((request) => request.url === EXPORT_ENDPOINTS.sales);
      expect(req.request.responseType).toBe('blob');
      req.flush(new Blob());
      http.verify();
    });

    it('observes full HTTP response including headers', () => {
      const { service, http } = setup();
      const params: SalesExportParams = {
        format: 'xlsx',
        level: 'summary',
        startDate: '2026-04-13',
        endDate: '2026-05-13',
      };

      service.exportSales(params).subscribe((response) => {
        expect(response instanceof HttpResponse).toBe(true);
        expect(response.status).toBe(200);
      });

      const req = http.expectOne((request) => request.url === EXPORT_ENDPOINTS.sales);
      req.flush(new Blob(), { status: 200, statusText: 'OK' });
      http.verify();
    });

    it('supports different export formats', () => {
      const { service, http } = setup();
      const formats = ['xlsx', 'pdf'] as const;

      formats.forEach((format) => {
        const params: SalesExportParams = {
          format,
          level: 'summary',
          startDate: '2026-04-13',
          endDate: '2026-05-13',
        };

        service.exportSales(params).subscribe();

        const req = http.expectOne((request) => request.url === EXPORT_ENDPOINTS.sales);
        expect(req.request.params.get('format')).toBe(format);
        req.flush(new Blob());
      });

      http.verify();
    });

    it('supports different export levels', () => {
      const { service, http } = setup();
      const levels = ['summary', 'lineItems'] as const;

      levels.forEach((level) => {
        const params: SalesExportParams = {
          format: 'xlsx',
          level,
          startDate: '2026-04-13',
          endDate: '2026-05-13',
        };

        service.exportSales(params).subscribe();

        const req = http.expectOne((request) => request.url === EXPORT_ENDPOINTS.sales);
        expect(req.request.params.get('level')).toBe(level);
        req.flush(new Blob());
      });

      http.verify();
    });
  });

  describe('exportProfitLoss', () => {
    it('sends GET request with all query parameters', () => {
      const { service, http } = setup();
      const params: ProfitLossExportParams = {
        from: '2026-04-13',
        to: '2026-05-13',
        type: 'saleReturn',
        search: 'customer',
        format: 'xlsx',
      };

      service.exportProfitLoss(params).subscribe();

      const req = http.expectOne((request) => {
        return (
          request.url === EXPORT_ENDPOINTS.profitLoss &&
          request.params.get('from') === '2026-04-13' &&
          request.params.get('to') === '2026-05-13' &&
          request.params.get('type') === 'saleReturn' &&
          request.params.get('search') === 'customer' &&
          request.params.get('format') === 'xlsx'
        );
      });

      expect(req.request.method).toBe('GET');
      req.flush(new Blob());
      http.verify();
    });
  });

  describe('extractFilename', () => {
    it('extracts filename from Content-Disposition header with UTF-8 encoding', () => {
      const { service } = setup();
      const headers = new HttpHeaders({
        'Content-Disposition': "attachment; filename*=UTF-8''sales-export-2026-05-13.xlsx",
      });
      const response = new HttpResponse<Blob>({ headers });

      const filename = service.extractFilename(response);
      expect(filename).toBe('sales-export-2026-05-13.xlsx');
    });

    it('extracts filename from Content-Disposition header with simple filename', () => {
      const { service } = setup();
      const headers = new HttpHeaders({
        'Content-Disposition': 'attachment; filename="sales-export-2026-05-13.xlsx"',
      });
      const response = new HttpResponse<Blob>({ headers });

      const filename = service.extractFilename(response);
      expect(filename).toBe('sales-export-2026-05-13.xlsx');
    });

    it('extracts filename with single quotes', () => {
      const { service } = setup();
      const headers = new HttpHeaders({
        'Content-Disposition': "attachment; filename='sales-export-2026-05-13.xlsx'",
      });
      const response = new HttpResponse<Blob>({ headers });

      const filename = service.extractFilename(response);
      expect(filename).toBe('sales-export-2026-05-13.xlsx');
    });

    it('returns fallback filename when Content-Disposition is missing', () => {
      const { service } = setup();
      const response = new HttpResponse<Blob>();

      const filename = service.extractFilename(response);
      expect(filename).toMatch(/^sales-export-\d{4}-\d{2}-\d{2}\.xlsx$/);
    });

    it('returns fallback filename when Content-Disposition does not contain filename', () => {
      const { service } = setup();
      const headers = new HttpHeaders({
        'Content-Disposition': 'attachment',
      });
      const response = new HttpResponse<Blob>({ headers });

      const filename = service.extractFilename(response);
      expect(filename).toMatch(/^sales-export-\d{4}-\d{2}-\d{2}\.xlsx$/);
    });

    it('returns today date in fallback filename', () => {
      const { service } = setup();
      const response = new HttpResponse<Blob>();

      const filename = service.extractFilename(response);
      const today = formatLocalIsoDate(new Date());
      expect(filename).toBe(`sales-export-${today}.xlsx`);
    });

    it('supports alternate fallback prefixes', () => {
      const { service } = setup();
      const response = new HttpResponse<Blob>();

      const filename = service.extractFilenameWithPrefix(response, 'profit-loss-export');
      expect(filename).toMatch(/^profit-loss-export-\d{4}-\d{2}-\d{2}\.xlsx$/);
    });
  });

  describe('triggerDownload', () => {
    it('creates download link and removes it after click', () => {
      const { service } = setup();
      const blob = new Blob(['test'], { type: 'text/plain' });
      const filename = 'test-export.xlsx';

      vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:mock-url');
      vi.spyOn(URL, 'revokeObjectURL');
      const anchor = document.createElement('a');
      const anchorClick = vi.fn();
      anchor.click = anchorClick;
      vi.spyOn(document, 'createElement').mockReturnValue(anchor);
      const appendSpy = vi.spyOn(document.body, 'appendChild');
      const removeSpy = vi.spyOn(document.body, 'removeChild');

      service.triggerDownload(blob, filename);

      expect(URL.createObjectURL).toHaveBeenCalledWith(blob);
      expect(appendSpy).toHaveBeenCalled();
      expect(anchorClick).toHaveBeenCalledTimes(1);
      expect(removeSpy).toHaveBeenCalled();
      expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:mock-url');

      vi.restoreAllMocks();
    });

    it('sets correct download filename on link element', () => {
      const { service } = setup();
      const blob = new Blob(['test'], { type: 'application/vnd.ms-excel' });
      const filename = 'sales-2026-05-13.xlsx';

      const anchor = document.createElement('a');
      anchor.click = vi.fn();
      const createElementSpy = vi.spyOn(document, 'createElement').mockReturnValue(anchor);

      vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:mock-url');
      vi.spyOn(document.body, 'appendChild');
      vi.spyOn(document.body, 'removeChild');

      service.triggerDownload(blob, filename);

      expect(createElementSpy).toHaveBeenCalledWith('a');
      expect(anchor.href).toBe('blob:mock-url');
      expect(anchor.download).toBe(filename);

      vi.restoreAllMocks();
    });
  });
});
