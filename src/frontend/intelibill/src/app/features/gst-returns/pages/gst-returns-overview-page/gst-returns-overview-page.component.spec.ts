import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { LocalizationService } from '../../../../core/i18n/localization.service';
import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import type {
  GstReturnPeriodSummaryDto,
  GstReturnPeriodsOverviewDto,
} from '../../services/gst-returns.models';
import { GstReturnsFacade } from '../../state/gst-returns.facade';
import { GstReturnsOverviewPageComponent } from './gst-returns-overview-page.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const SAMPLE_HASH = 'f'.repeat(64);

function makePeriod(overrides: Partial<GstReturnPeriodSummaryDto> = {}): GstReturnPeriodSummaryDto {
  return {
    returnType: 'Gstr1',
    periodKind: 'Month',
    period: '2026-10',
    periodStart: '2026-10-01',
    periodEnd: '2026-10-31',
    status: 'Prepared',
    preparedAt: '2026-11-05T10:00:00Z',
    preparedHash: SAMPLE_HASH,
    filedAt: null,
    filedOn: null,
    arn: null,
    filedHash: null,
    carriedForwardCount: 2,
    ...overrides,
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstReturnsOverviewPageComponent', () => {
  const isOwner = signal(true);
  const selectedFiscalYear = signal(2026);
  const periodsOverview = signal<GstReturnPeriodsOverviewDto | null>(null);
  const periods = signal<readonly GstReturnPeriodSummaryDto[]>([]);
  const periodsLoading = signal(false);
  const submitting = signal(false);
  const periodsErrorKey = signal('');

  const facadeMock = {
    selectedFiscalYear,
    periodsOverview,
    periods,
    periodsLoading,
    submitting,
    periodsErrorKey,
    loadPeriods: vi.fn(),
    fileReturn: vi.fn(),
    clearPeriodsFeedback: vi.fn(),
  };

  function createSut() {
    TestBed.configureTestingModule({
      imports: [
        GstReturnsOverviewPageComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
        }),
      ],
      providers: [
        provideRouter([]),
        { provide: GstReturnsFacade, useValue: facadeMock },
        { provide: ShopPermissionsService, useValue: { isOwnerOfActiveShop: isOwner } },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
      ],
    });
    const fixture = TestBed.createComponent(GstReturnsOverviewPageComponent);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    if (typeof globalThis.ResizeObserver === 'undefined') {
      globalThis.ResizeObserver = class {
        observe(): void {}
        unobserve(): void {}
        disconnect(): void {}
      };
    }
    TestBed.resetTestingModule();
    vi.clearAllMocks();
    isOwner.set(true);
    selectedFiscalYear.set(2026);
    periodsLoading.set(false);
    submitting.set(false);
    periodsErrorKey.set('');
    const list = [
      makePeriod({ status: 'Prepared', period: '2026-10' }),
      makePeriod({
        status: 'Filed',
        period: '2026-09',
        arn: 'AA2909261234567',
        filedOn: '2026-10-10',
        carriedForwardCount: 0,
      }),
    ];
    periods.set(list);
    periodsOverview.set({
      fiscalYear: 2026,
      applicable: true,
      taxRegime: 'Regular',
      gstin: '29ABCDE1234F1Z5',
      filingFrequency: 'Monthly',
      periods: list,
    });
  });

  it('loads periods on init, maps rows with owner-only Mark Filed, and keeps Filed periods terminal', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;

    expect(facadeMock.loadPeriods).toHaveBeenCalledWith(2026);
    const rows = component.tableRows();
    expect(rows).toHaveLength(2);
    expect(rows[0].canMarkFiled).toBe(true);
    expect(rows[0].canOpenGstr1).toBe(true);
    expect(rows[0].gstr1QueryParams).toEqual({ type: 'gstr1', period: '2026-10' });
    expect(rows[1].canMarkFiled).toBe(false);
    expect(rows[1].arnDisplay).toBe('AA2909261234567');

    // Manager does not see Mark Filed action.
    isOwner.set(false);
    expect(component.tableRows()[0].canMarkFiled).toBe(false);
  });

  it('shows not-applicable empty state for composition and unregistered shops', () => {
    periods.set([]);
    periodsOverview.set({
      fiscalYear: 2026,
      applicable: false,
      taxRegime: 'Composition',
      gstin: '29ABCDE1234F1Z5',
      filingFrequency: null,
      periods: [],
    });

    const fixture = createSut();
    expect(fixture.componentInstance.isNotApplicable()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('GST returns not applicable');
  });

  it('opens file dialog for a prepared period and dispatches fileReturn on confirm', () => {
    const fixture = createSut();
    const component = fixture.componentInstance;

    component.onOpenFileDialog(component.tableRows()[0]);
    expect(component.fileDialogOpen()).toBe(true);

    component.onConfirmFile({ arn: 'AA2910261234567', filedOn: '2026-11-10' });
    expect(facadeMock.fileReturn).toHaveBeenCalledWith({
      returnType: 'gstr1',
      period: '2026-10',
      expectedHash: SAMPLE_HASH,
      arn: 'AA2910261234567',
      filedOn: '2026-11-10',
    });
  });

  it('reloads periods when fiscal year changes', () => {
    const fixture = createSut();
    fixture.componentInstance.onFiscalYearChange(2025);
    expect(facadeMock.loadPeriods).toHaveBeenCalledWith(2025);
  });

  it('filters rows by return type and status and computes KPI summary counts', () => {
    const list = [
      makePeriod({ returnType: 'Gstr1', status: 'Prepared', period: '2026-10' }),
      makePeriod({ returnType: 'Gstr3b', status: 'Open', period: '2026-10', preparedHash: null }),
      makePeriod({ returnType: 'Gstr1', status: 'Filed', period: '2026-09', arn: 'AA2909261234567' }),
    ];
    periods.set(list);
    periodsOverview.set({
      fiscalYear: 2026,
      applicable: true,
      taxRegime: 'Regular',
      gstin: '29ABCDE1234F1Z5',
      filingFrequency: 'Monthly',
      periods: list,
    });

    const fixture = createSut();
    const component = fixture.componentInstance;

    expect(component.kpiItems().map((item) => item.value)).toEqual(['3', '1', '1', '1']);
    expect(component.tableRows()[1].canOpenGstr3b).toBe(true);
    expect(component.tableRows()[1].gstr3bQueryParams).toEqual({ period: '2026-10' });

    component.setReturnTypeFilter('Gstr3b');
    expect(component.filteredRows()).toHaveLength(1);
    expect(component.filteredRows()[0].returnType).toBe('Gstr3b');

    component.setStatusFilter('Filed');
    expect(component.filteredRows()).toHaveLength(0);

    component.clearFilters();
    expect(component.filteredRows()).toHaveLength(3);
  });
});
