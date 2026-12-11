import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import type { ExportJobDto } from '@intelibill/api';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';

import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { SalesExportToolbarComponent } from './sales-export-toolbar.component';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';

const enIN = JSON.parse(readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8')) as Record<string, unknown>;

const queuedJob: ExportJobDto = {
  id: 'job-sales-1',
  shopId: 'shop-1',
  kind: 'Sales',
  state: 'Queued',
  operationKey: 'op-1',
  parameters: { format: 'pdf', level: 'line-items' },
  requestedBy: 'user-1',
  createdAt: '2026-05-13T12:00:00.000Z',
  startedAt: null,
  completedAt: null,
  expiresAt: null,
  fileName: null,
  contentType: null,
  sizeBytes: null,
  contentSha256: null,
  resultMetadata: null,
  errorCode: null,
  errorMessage: null,
  canDownload: false,
};

const exportJobs = {
  enqueue: vi.fn(),
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SalesExportToolbarComponent', () => {
  beforeEach(() => {
    exportJobs.enqueue.mockReset();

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
        { provide: ExportJobsNotificationSource, useValue: exportJobs },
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

  it('enqueues an async sales export job with controlled values and mapped line-items level', () => {
    exportJobs.enqueue.mockReturnValue(of(queuedJob));

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    const startDate = new Date('2026-05-01T12:00:00.000Z');
    const endDate = new Date('2026-05-13T12:00:00.000Z');
    fixture.componentRef.setInput('startDate', startDate);
    fixture.componentRef.setInput('endDate', endDate);
    fixture.componentRef.setInput('level', 'lineItems');
    fixture.detectChanges();

    fixture.componentInstance.exportToPdf();

    expect(exportJobs.enqueue).toHaveBeenCalledWith({
      operationKey: expect.any(String),
      kind: 'Sales',
      parameters: {
        format: 'pdf',
        level: 'line-items',
        startDate: formatLocalIsoDate(startDate),
        endDate: formatLocalIsoDate(endDate),
      },
    });
  });

  it('rejects invalid date ranges before exporting', () => {
    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    const transloco = TestBed.inject(TranslocoService);
    fixture.componentRef.setInput('startDate', new Date('2026-05-13T12:00:00.000Z'));
    fixture.componentRef.setInput('endDate', new Date('2026-05-01T12:00:00.000Z'));
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    fixture.detectChanges();

    expect(exportJobs.enqueue).not.toHaveBeenCalled();
    expect(fixture.componentInstance.exportError()).toBe(transloco.translate('sales.export.validation.invalidDateRange'));
  });

  it('disables export controls while enqueue request is in progress', () => {
    const subject = new Subject<ExportJobDto>();
    exportJobs.enqueue.mockReturnValue(subject.asObservable());

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();
    const native = fixture.nativeElement as HTMLElement;
    const trigger = native.querySelector('[data-export-trigger]') as HTMLButtonElement;

    fixture.componentInstance.exportToExcel();
    fixture.detectChanges();

    expect(fixture.componentInstance.isExporting()).toBe(true);
    expect(trigger.disabled).toBe(true);
    expect(fixture.componentInstance.exportMenuItems().every((item) => item.disabled)).toBe(true);

    subject.next(queuedJob);
    subject.complete();
    fixture.detectChanges();

    expect(fixture.componentInstance.isExporting()).toBe(false);
    expect(trigger.disabled).toBe(false);
  });

  it('shows the translated message for an export the server refuses', () => {
    const responseError = new HttpErrorResponse({
      status: 400,
      error: { code: 'Export.DateRangeTooLong', title: 'Export.DateRangeTooLong', status: 400 },
    });
    exportJobs.enqueue.mockReturnValue(throwError(() => responseError));
    const transloco = TestBed.inject(TranslocoService);

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    fixture.detectChanges();

    expect(fixture.componentInstance.exportError()).toBe(transloco.translate('apiErrors.exportDateRangeTooLong'));
    const errorText = fixture.nativeElement.querySelector('[data-export-error]')?.textContent;
    expect(errorText).toContain('Choose a date range of up to 366 days.');
  });

  it('never shows raw server text for an unrecognised failure', () => {
    const responseError = new HttpErrorResponse({
      status: 500,
      error: { message: 'Export generation failed' },
    });
    exportJobs.enqueue.mockReturnValue(throwError(() => responseError));
    const transloco = TestBed.inject(TranslocoService);

    const fixture = TestBed.createComponent(SalesExportToolbarComponent);
    fixture.detectChanges();

    fixture.componentInstance.exportToExcel();
    expect(fixture.componentInstance.exportError()).toBe(transloco.translate('sales.export.error.unexpected'));
  });
});
