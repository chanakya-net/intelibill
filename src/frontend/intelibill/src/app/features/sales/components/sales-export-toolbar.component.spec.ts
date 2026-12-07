import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { SalesExportService } from '../services/sales-export.service';
import { SalesExportToolbarComponent } from './sales-export-toolbar.component';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';

const enIN = JSON.parse(readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8')) as Record<string, unknown>;

const salesExportService = {
  exportSales: vi.fn(),
  extractFilename: vi.fn(),
  triggerDownload: vi.fn(),
};

describe('SalesExportToolbarComponent', () => {
  beforeEach(() => {
    salesExportService.exportSales.mockReset();
    salesExportService.extractFilename.mockReset();
    salesExportService.triggerDownload.mockReset();

    salesExportService.extractFilename.mockReturnValue('sales-export.xlsx');
    salesExportService.triggerDownload.mockReturnValue(undefined);

    TestBed.configureTestingModule({
      imports: [
        SalesExportToolbarComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
      providers: [
        provideRouter([]),
        { provide: SalesExportService, useValue: salesExportService },
        { provide: ShopPermissionsService, useValue: { isOwnerOrManagerOfActiveShop: () => true } },
      ],
    }).compileComponents();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('defaults date range to the last 30 days and level to summary', async () => {
    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();

    const today = new Date();
    const expectedStart = new Date(today);
    expectedStart.setDate(today.getDate() - 30);

    expect(component.startDate().toDateString()).toBe(expectedStart.toDateString());
    expect(component.endDate().toDateString()).toBe(today.toDateString());
    expect(component.level()).toBe('summary');
  });

  it('accepts controlled date and level inputs', async () => {
    const startDate = new Date('2026-05-01T12:00:00.000Z');
    const endDate = new Date('2026-05-13T12:00:00.000Z');

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.componentRef.setInput('startDate', startDate);
    fixture.componentRef.setInput('endDate', endDate);
    fixture.componentRef.setInput('level', 'lineItems');
    fixture.detectChanges();

    expect(fixture.componentInstance.startDate().toISOString()).toBe(startDate.toISOString());
    expect(fixture.componentInstance.endDate().toISOString()).toBe(endDate.toISOString());
    expect(fixture.componentInstance.level()).toBe('lineItems');
  });

  it('renders an accessible export menu trigger with format actions', async () => {
    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();

    const trigger = fixture.nativeElement.querySelector('[data-export-trigger]') as HTMLButtonElement;
    expect(trigger).toBeTruthy();
    expect(trigger.getAttribute('aria-haspopup')).toBe('menu');
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    trigger.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    const menu = document.querySelector('[role="menu"]');
    expect(menu).toBeTruthy();
    expect(menu?.querySelectorAll('[role="menuitem"]').length).toBe(3);
    expect(fixture.componentInstance.exportMenuItems().map((item) => item.id)).toEqual(['xlsx', 'pdf']);
    expect(menu?.querySelector('a')?.getAttribute('href')).toBe('/reports/tally');
    fixture.destroy();
  });

  it('exports the controlled values with requested format', () => {
    const response = new HttpResponse({ status: 200, body: new Blob(['sales']) });
    salesExportService.exportSales.mockReturnValue(of(response));

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    const startDate = new Date('2026-05-01T12:00:00.000Z');
    const endDate = new Date('2026-05-13T12:00:00.000Z');
    fixture.componentRef.setInput('startDate', startDate);
    fixture.componentRef.setInput('endDate', endDate);
    fixture.componentRef.setInput('level', 'lineItems');
    fixture.detectChanges();

    fixture.componentInstance.exportToPdf();

    expect(salesExportService.exportSales).toHaveBeenCalledWith({
      format: 'pdf',
      level: 'lineItems',
      startDate: formatLocalIsoDate(startDate),
      endDate: formatLocalIsoDate(endDate),
    });
    expect(salesExportService.triggerDownload).toHaveBeenCalledWith(response.body!, 'sales-export.xlsx');
  });

  it('rejects invalid date ranges before exporting', () => {
    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    const transloco = TestBed.inject(TranslocoService);
    fixture.componentRef.setInput('startDate', new Date('2026-05-13T12:00:00.000Z'));
    fixture.componentRef.setInput('endDate', new Date('2026-05-01T12:00:00.000Z'));
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    fixture.detectChanges();

    expect(salesExportService.exportSales).not.toHaveBeenCalled();
    expect(fixture.componentInstance.exportError()).toBe(transloco.translate('sales.export.validation.invalidDateRange'));
  });

  it('disables export controls while export is in progress', () => {
    const subject = new Subject<HttpResponse<Blob>>();
    salesExportService.exportSales.mockReturnValue(subject.asObservable());

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();
    const native = fixture.nativeElement as HTMLElement;
    const trigger = native.querySelector('[data-export-trigger]') as HTMLButtonElement;

    fixture.componentInstance.exportToExcel();
    fixture.detectChanges();

    expect(fixture.componentInstance.isExporting()).toBe(true);
    expect(trigger.disabled).toBe(true);
    expect(fixture.componentInstance.exportMenuItems().every((item) => item.disabled)).toBe(true);

    const response = new HttpResponse({ status: 200, body: new Blob(['sales']) });
    subject.next(response);
    subject.complete();
    fixture.detectChanges();

    expect(fixture.componentInstance.isExporting()).toBe(false);
    expect(trigger.disabled).toBe(false);
  });

  it('shows the translated message for an export the server refuses', async () => {
    const problem = { code: 'Export.DateRangeTooLong', title: 'Export.DateRangeTooLong', status: 400 };
    const responseError = new HttpErrorResponse({
      status: 400,
      error: new Blob([JSON.stringify(problem)], { type: 'application/problem+json' }),
    });
    salesExportService.exportSales.mockReturnValue(throwError(() => responseError));
    const transloco = TestBed.inject(TranslocoService);

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    await vi.waitFor(() =>
      expect(fixture.componentInstance.exportError()).toBe(transloco.translate('apiErrors.exportDateRangeTooLong')),
    );
    fixture.detectChanges();

    const errorText = fixture.nativeElement.querySelector('[data-export-error]')?.textContent;
    expect(errorText).toContain('Choose a date range of up to 366 days.');
  });

  it('never shows raw server text for an unrecognised failure', async () => {
    const responseError = new HttpErrorResponse({
      status: 500,
      error: { message: 'Export generation failed' },
    });
    salesExportService.exportSales.mockReturnValue(throwError(() => responseError));
    const transloco = TestBed.inject(TranslocoService);

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    await vi.waitFor(() =>
      expect(fixture.componentInstance.exportError()).toBe(transloco.translate('sales.export.error.unexpected')),
    );
  });
});
