import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { BehaviorSubject } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { LocalizationService } from '../../../../core/i18n/localization.service';
import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import {
  GSTR1_SECTION_ORDER,
  type Gstr1ExportFormat,
  type Gstr1SectionId,
  type Gstr1SummaryDto,
} from '../../services/gst-returns.models';
import { GstReturnsFacade } from '../../state/gst-returns.facade';
import { Gstr1PageComponent } from './gstr1-page.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const SAMPLE_HASH = 'd'.repeat(64);

function makeSummary(overrides: Partial<Gstr1SummaryDto> = {}): Gstr1SummaryDto {
  return {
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
    carriedForwardCount: 1,
    unprojectedSalesCount: 2,
    totals: {
      taxableValue: 12000,
      igst: 1800,
      cgst: 180,
      sgstUtgst: 180,
      cess: 0,
      documentCount: 4,
    },
    sectionCounts: {
      b2b: 1,
      b2cl: 1,
      b2cs: 1,
      cdnr: 1,
      cdnur: 1,
      exemp: 1,
      hsnB2b: 1,
      hsnB2c: 1,
      docs: 1,
    },
    sections: {
      ...outwardSales(),
      ...creditNotes(),
      exemp: [{ supplyType: 'INTRAB2C', nilRated: 0, exempt: 500, nonGst: 0 }],
      ...hsnRows(),
      docs: [
        {
          documentType: 'Invoices for outward supply',
          series: 'A',
          from: 'A/2627/000001',
          to: 'A/2627/000011',
          totalCount: 11,
          cancelledCount: 1,
          netIssuedCount: 10,
        },
      ],
    },
    checklist: [
      { code: 'SnapshotlessSales', severity: 'Blocking', count: 1, samples: ['INV-99'] },
      { code: 'NeedsClassReview', severity: 'Info', count: 3, samples: ['Legacy Rice'] },
    ],
    ...overrides,
  };
}

function creditNotes(): Pick<Gstr1SummaryDto['sections'], 'cdnr' | 'cdnur'> {
  return {
    cdnr: [
      {
        recipientGstin: '33ABCDE1234F1Z2',
        recipientName: 'Buyer A',
        noteNumber: 'CN/2627/000001',
        noteDate: '2026-10-15',
        noteValue: 118,
        placeOfSupply: '33',
        rate: 18,
        taxableValue: 100,
        igst: 18,
        cgst: 0,
        sgstUtgst: 0,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
    cdnur: [
      {
        supplyCategory: 'B2CL',
        noteNumber: 'CN/2627/000002',
        noteDate: '2026-10-16',
        noteValue: 1180,
        placeOfSupply: '33',
        rate: 18,
        taxableValue: 1000,
        igst: 180,
        cgst: 0,
        sgstUtgst: 0,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
  };
}

function hsnRows(): Pick<Gstr1SummaryDto['sections'], 'hsnB2b' | 'hsnB2c'> {
  return {
    hsnB2b: [
      {
        hsn: '8471',
        description: 'Laptop',
        uqc: 'NOS',
        quantity: 1,
        rate: 18,
        taxableValue: 10000,
        igst: 1800,
        cgst: 0,
        sgstUtgst: 0,
        cess: 0,
      },
    ],
    hsnB2c: [
      {
        hsn: '8471',
        description: 'Laptop',
        uqc: 'NOS',
        quantity: 1,
        rate: 18,
        taxableValue: 2000,
        igst: 0,
        cgst: 180,
        sgstUtgst: 180,
        cess: 0,
      },
    ],
  };
}

function outwardSales(): Pick<Gstr1SummaryDto['sections'], 'b2b' | 'b2cl' | 'b2cs'> {
  return {
    b2b: [
      {
        recipientGstin: '33ABCDE1234F1Z2',
        recipientName: 'Buyer A',
        invoiceNumber: 'A/2627/000010',
        invoiceDate: '2026-10-05',
        invoiceValue: 11800,
        placeOfSupply: '33',
        rate: 18,
        taxableValue: 10000,
        igst: 1800,
        cgst: 0,
        sgstUtgst: 0,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
    b2cl: [
      {
        invoiceNumber: 'A/2627/000011',
        invoiceDate: '2026-10-06',
        invoiceValue: 120000,
        placeOfSupply: '33',
        rate: 18,
        taxableValue: 101694.92,
        igst: 18305.08,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
    b2cs: [
      {
        supplyType: 'INTRA',
        placeOfSupply: '29',
        rate: 18,
        taxableValue: 2000,
        igst: 0,
        cgst: 180,
        sgstUtgst: 180,
        cess: 0,
      },
    ],
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Gstr1PageComponent', () => {
  const queryParamMap$ = new BehaviorSubject(convertToParamMap({ type: 'gstr1', period: '2026-10' }));
  const isOwner = signal(true);
  const gstr1Summary = signal<Gstr1SummaryDto | null>(null);
  const gstr1ActiveSection = signal<Gstr1SectionId>('b2b');
  const gstr1Loading = signal(false);
  const gstr1DownloadingFormat = signal<Gstr1ExportFormat | null>(null);
  const gstr1Backfilling = signal(false);
  const submitting = signal(false);
  const gstr1ErrorKey = signal('');
  const periodsErrorKey = signal('');
  const gstr1HasBlockingIssues = signal(false);

  const facadeMock = {
    gstr1Summary,
    gstr1ActiveSection,
    gstr1Loading,
    gstr1DownloadingFormat,
    gstr1Backfilling,
    submitting,
    gstr1ErrorKey,
    periodsErrorKey,
    gstr1HasBlockingIssues,
    loadGstr1Summary: vi.fn(),
    setGstr1ActiveSection: vi.fn((section: Gstr1SectionId) => gstr1ActiveSection.set(section)),
    downloadGstr1Export: vi.fn(),
    prepareReturn: vi.fn(),
    fileReturn: vi.fn(),
    backfillOutwardLedger: vi.fn(),
    clearPeriodsFeedback: vi.fn(),
    clearGstr1Error: vi.fn(),
  };

  function createSut() {
    TestBed.configureTestingModule({
      imports: [
        Gstr1PageComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
        }),
      ],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: queryParamMap$.asObservable() } },
        { provide: GstReturnsFacade, useValue: facadeMock },
        { provide: ShopPermissionsService, useValue: { isOwnerOfActiveShop: isOwner } },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
      ],
    });
    const fixture = TestBed.createComponent(Gstr1PageComponent);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
    queryParamMap$.next(convertToParamMap({ type: 'gstr1', period: '2026-10' }));
    isOwner.set(true);
    gstr1ActiveSection.set('b2b');
    gstr1Loading.set(false);
    gstr1DownloadingFormat.set(null);
    gstr1Backfilling.set(false);
    submitting.set(false);
    gstr1ErrorKey.set('');
    periodsErrorKey.set('');
    gstr1Summary.set(makeSummary());
    gstr1HasBlockingIssues.set(true);
  });

  it('loads summary from query params, disables prepare when blocking issues exist, and surfaces NeedsClassReview', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;

    expect(facadeMock.loadGstr1Summary).toHaveBeenCalledWith('gstr1', '2026-10');
    expect(component.canMarkPrepared()).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Legacy 0% lines defaulted to Exempt');
    expect(fixture.nativeElement.textContent).toContain('Open Offline Reconciliation');
    expect(fixture.nativeElement.textContent).toContain('Rebuild Outward Ledger');
  });

  it('enables prepare when blocking issues are cleared and sends figuresHash', () => {
    gstr1Summary.set(makeSummary({ checklist: [], isDraft: true }));
    gstr1HasBlockingIssues.set(false);

    const fixture = createSut();
    const component = fixture.componentInstance;
    expect(component.canMarkPrepared()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('Draft report:');

    component.onMarkPrepared();
    expect(facadeMock.prepareReturn).toHaveBeenCalledWith('gstr1', '2026-10', SAMPLE_HASH);
  });

  it('triggers JSON and Excel downloads and owner outward-ledger backfill through facade', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;

    component.onDownload('json');
    expect(facadeMock.downloadGstr1Export).toHaveBeenCalledWith('gstr1', '2026-10', 'json');

    component.onDownload('xlsx');
    expect(facadeMock.downloadGstr1Export).toHaveBeenCalledWith('gstr1', '2026-10', 'xlsx');

    component.onBackfillOutwardLedger();
    expect(facadeMock.backfillOutwardLedger).toHaveBeenCalledWith('gstr1', '2026-10');
  });

  it('renders every GSTR-1 section table cleanly when activeSection switches', () => {
    const fixture = createSut();

    for (const section of GSTR1_SECTION_ORDER) {
      gstr1ActiveSection.set(section);
      fixture.detectChanges();
      const headers = fixture.nativeElement.querySelectorAll('thead th');
      expect(headers.length, `section ${section} should render columns`).toBeGreaterThanOrEqual(4);
    }
  });

  it('navigates query params on period or return-type change and opens file dialog when Prepared', () => {
    gstr1Summary.set(
      makeSummary({
        status: 'Prepared',
        preparedHash: SAMPLE_HASH,
        checklist: [],
      }),
    );
    gstr1HasBlockingIssues.set(false);

    const fixture = createSut();
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    fixture.componentInstance.onPeriodChange('2026-11');
    expect(navSpy).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { type: 'gstr1', period: '2026-11' } }),
    );

    fixture.componentInstance.onOpenFileDialog();
    expect(fixture.componentInstance.fileDialogOpen()).toBe(true);

    fixture.componentInstance.onConfirmFile({ arn: 'AA2910261234567', filedOn: '2026-11-10' });
    expect(facadeMock.fileReturn).toHaveBeenCalledWith({
      returnType: 'gstr1',
      period: '2026-10',
      expectedHash: SAMPLE_HASH,
      arn: 'AA2910261234567',
      filedOn: '2026-11-10',
    });
  });

  it('steps periods via compact nav buttons, collapses checklist details, and switches section tabs', () => {
    gstr1Summary.set(
      makeSummary({
        sectionCounts: {
          b2b: 1,
          b2cl: 1,
          b2cs: 1,
          cdnr: 1,
          cdnur: 0,
          exemp: 1,
          hsnB2b: 1,
          hsnB2c: 1,
          docs: 1,
        },
      }),
    );

    const fixture = createSut();
    const host = fixture.nativeElement as HTMLElement;
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const prevButton = host.querySelector<HTMLButtonElement>('button[aria-label="Previous period"]');
    const nextButton = host.querySelector<HTMLButtonElement>('button[aria-label="Next period"]');
    expect(prevButton).not.toBeNull();
    expect(nextButton).not.toBeNull();

    prevButton?.click();
    expect(navSpy).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { type: 'gstr1', period: '2026-09' } }),
    );

    nextButton?.click();
    expect(navSpy).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { type: 'gstr1', period: '2026-11' } }),
    );

    const toggleButton = host.querySelector<HTMLButtonElement>('.gstr1-checklist__toggle');
    expect(host.querySelectorAll('.gstr1-checklist__item').length).toBe(2);
    toggleButton?.click();
    fixture.detectChanges();
    expect(host.querySelectorAll('.gstr1-checklist__item').length).toBe(0);
    toggleButton?.click();
    fixture.detectChanges();
    expect(host.querySelectorAll('.gstr1-checklist__item').length).toBe(2);

    const tabs = [...host.querySelectorAll<HTMLButtonElement>('button[role="tab"]')];
    expect(tabs.length).toBe(GSTR1_SECTION_ORDER.length);
    const cdnurTab = tabs[GSTR1_SECTION_ORDER.indexOf('cdnur')];
    expect(cdnurTab.classList.contains('gstr1-section-tabs__tab--empty')).toBe(true);
    tabs[1].click();
    expect(facadeMock.setGstr1ActiveSection).toHaveBeenCalledWith('b2cl');
  });
});
