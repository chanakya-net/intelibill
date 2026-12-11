import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { IbToastService } from '@intelibill/ui';
import { TranslocoService } from '@jsverse/transloco';
import { provideMockActions } from '@ngrx/effects/testing';
import type { Action } from '@ngrx/store';
import { provideState, provideStore } from '@ngrx/store';
import type { Observable } from 'rxjs';
import { firstValueFrom, of, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import type {
  GstReturnPeriodDetailDto,
  GstReturnPeriodsOverviewDto,
  Gstr1SummaryDto,
} from '../services/gst-returns.models';
import { GstReturnsService } from '../services/gst-returns.service';
import { Gstr1Service } from '../services/gstr1.service';
import { GstReturnsActions } from './gst-returns.actions';
import { GstReturnsEffects } from './gst-returns.effects';
import { GstReturnsFacade } from './gst-returns.facade';
import { gstReturnsFeature, gstReturnsReducer, initialGstReturnsState } from './gst-returns.reducer';
import {
  selectGstr1BlockingCount,
  selectGstr1HasBlockingIssues,
  selectIsGstApplicable,
} from './gst-returns.selectors';

const SAMPLE_HASH = 'c'.repeat(64);
const SAMPLE_ARN = 'AA2910261234567';

function sampleOverview(): GstReturnPeriodsOverviewDto {
  return {
    fiscalYear: 2026,
    applicable: true,
    taxRegime: 'Regular',
    gstin: '29ABCDE1234F1Z5',
    filingFrequency: 'Monthly',
    periods: [
      {
        returnType: 'Gstr1',
        periodKind: 'Month',
        period: '2026-10',
        periodStart: '2026-10-01',
        periodEnd: '2026-10-31',
        status: 'Open',
        preparedAt: null,
        preparedHash: null,
        filedAt: null,
        filedOn: null,
        arn: null,
        filedHash: null,
        carriedForwardCount: 1,
      },
    ],
  };
}

function sampleDetail(status: 'Prepared' | 'Filed'): GstReturnPeriodDetailDto {
  return {
    gstin: '29ABCDE1234F1Z5',
    returnType: 'Gstr1',
    periodKind: 'Month',
    period: '2026-10',
    periodStart: '2026-10-01',
    periodEnd: '2026-10-31',
    status,
    preparedAt: '2026-11-05T10:00:00Z',
    preparedHash: SAMPLE_HASH,
    filedAt: status === 'Filed' ? '2026-11-06T10:00:00Z' : null,
    filedOn: status === 'Filed' ? '2026-11-06' : null,
    arn: status === 'Filed' ? SAMPLE_ARN : null,
    filedHash: status === 'Filed' ? SAMPLE_HASH : null,
    carriedForwardCount: 1,
    events: [],
  };
}

function sampleSummary(): Gstr1SummaryDto {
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
    totals: { taxableValue: 5000, igst: 900, cgst: 0, sgstUtgst: 0, cess: 0, documentCount: 3 },
    sectionCounts: { b2b: 2, b2cl: 0, b2cs: 1, cdnr: 0, cdnur: 0, exemp: 0, hsnB2b: 1, hsnB2c: 1, docs: 1 },
    sections: { b2b: [], b2cl: [], b2cs: [], cdnr: [], cdnur: [], exemp: [], hsnB2b: [], hsnB2c: [], docs: [] },
    checklist: [
      { code: 'MissingHsn', severity: 'Blocking', count: 1, samples: ['Item A'] },
      { code: 'NeedsClassReview', severity: 'Info', count: 2, samples: ['Item B'] },
    ],
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GST returns store (reducer, selectors, effects, facade)', () => {
  it('merges prepare and file transitions into both overview periods and gstr1 summary', () => {
    let state = gstReturnsReducer(
      initialGstReturnsState,
      GstReturnsActions.loadPeriodsSucceeded({ overview: sampleOverview() }),
    );
    state = gstReturnsReducer(
      state,
      GstReturnsActions.loadGstr1SummarySucceeded({ summary: sampleSummary() }),
    );

    expect(selectIsGstApplicable.projector(state.periods.overview)).toBe(true);
    expect(selectGstr1HasBlockingIssues.projector(state.gstr1.summary)).toBe(true);
    expect(selectGstr1BlockingCount.projector(state.gstr1.summary)).toBe(1);

    state = gstReturnsReducer(
      state,
      GstReturnsActions.prepareReturnSucceeded({ detail: sampleDetail('Prepared') }),
    );
    expect(state.periods.overview?.periods[0]?.status).toBe('Prepared');
    expect(state.gstr1.summary?.status).toBe('Prepared');
    expect(state.periods.lastAction).toBe('prepared');

    state = gstReturnsReducer(
      state,
      GstReturnsActions.fileReturnSucceeded({ detail: sampleDetail('Filed') }),
    );
    expect(state.periods.overview?.periods[0]?.status).toBe('Filed');
    expect(state.periods.overview?.periods[0]?.arn).toBe(SAMPLE_ARN);
    expect(state.gstr1.summary?.status).toBe('Filed');
    expect(state.gstr1.summary?.arn).toBe(SAMPLE_ARN);
    expect(state.periods.lastAction).toBe('filed');
  });

  it('drops the shown GSTR-1 figures only when another period or return type is requested', () => {
    const loaded = gstReturnsReducer(
      initialGstReturnsState,
      GstReturnsActions.loadGstr1SummarySucceeded({ summary: sampleSummary() }),
    );

    const reloaded = gstReturnsReducer(
      loaded,
      GstReturnsActions.loadGstr1SummaryRequested({ returnType: 'gstr1', period: '2026-10' }),
    );
    expect(reloaded.gstr1.summary).toEqual(sampleSummary());

    const otherPeriod = gstReturnsReducer(
      loaded,
      GstReturnsActions.loadGstr1SummaryRequested({ returnType: 'gstr1', period: '2026-09' }),
    );
    expect(otherPeriod.gstr1.summary).toBeNull();
    const failed = gstReturnsReducer(otherPeriod, GstReturnsActions.loadGstr1SummaryFailed({ errorKey: 'apiErrors.failed' }));
    expect(failed.gstr1.summary).toBeNull();

    const otherType = gstReturnsReducer(
      loaded,
      GstReturnsActions.loadGstr1SummaryRequested({ returnType: 'iff', period: '2026-10' }),
    );
    expect(otherType.gstr1.summary).toBeNull();
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('effects', () => {
    let actions$: Observable<Action>;
    let effects: GstReturnsEffects;
    const gstReturnsService = {
      getPeriods: vi.fn(),
      getPeriodDetail: vi.fn(),
      prepareReturn: vi.fn(),
      fileReturn: vi.fn(),
    };
    const gstr1Service = {
      getSummary: vi.fn(),
      exportReport: vi.fn(),
      triggerDownload: vi.fn(),
      backfillOutwardLedger: vi.fn(),
    };
    const exportJobs = {
      enqueue: vi.fn(),
    };
    const toast = { show: vi.fn() };
    const transloco = { translate: vi.fn((key: string) => key) };

    function createEffectsSut(source$: Observable<Action>) {
      actions$ = source$;
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [
          GstReturnsEffects,
          ApiErrorMessageService,
          provideMockActions(() => actions$),
          { provide: GstReturnsService, useValue: gstReturnsService },
          { provide: Gstr1Service, useValue: gstr1Service },
          { provide: ExportJobsNotificationSource, useValue: exportJobs },
          { provide: IbToastService, useValue: toast },
          { provide: TranslocoService, useValue: transloco },
        ],
      });
      effects = TestBed.inject(GstReturnsEffects);
    }

    beforeEach(() => {
      vi.clearAllMocks();
    });

    it('enqueues an async Gstr1 export job inside downloadGstr1Export$', async () => {
      exportJobs.enqueue.mockReturnValue(of({ id: 'job-gstr1-1', state: 'Queued' }));
      createEffectsSut(
        of(
          GstReturnsActions.downloadGstr1ExportRequested({
            returnType: 'gstr1',
            period: '2026-10',
            format: 'json',
          }),
        ),
      );

      const action = await firstValueFrom(effects.downloadGstr1Export$);
      expect(exportJobs.enqueue).toHaveBeenCalledWith({
        operationKey: expect.any(String),
        kind: 'Gstr1',
        parameters: { returnType: 'gstr1', period: '2026-10', format: 'json' },
      });
      expect(action).toEqual(
        GstReturnsActions.downloadGstr1ExportSucceeded({
          format: 'json',
          figuresHash: null,
        }),
      );
    });

    it('maps error codes when GSTR-1 export enqueue fails', async () => {
      exportJobs.enqueue.mockReturnValue(
        throwError(
          () => new HttpErrorResponse({ status: 422, error: { code: 'GstReturn.Gstr1BlockingIssues' } }),
        ),
      );
      createEffectsSut(
        of(GstReturnsActions.downloadGstr1ExportRequested({ returnType: 'gstr1', period: '2026-10', format: 'json' })),
      );

      const action = await firstValueFrom(effects.downloadGstr1Export$);
      expect(action).toEqual(
        GstReturnsActions.downloadGstr1ExportFailed({ errorKey: 'apiErrors.gstReturnGstr1BlockingIssues' }),
      );
    });

    it('maps API error codes when prepareReturn fails', async () => {
      gstReturnsService.prepareReturn.mockReturnValue(
        throwError(() => ({ error: { code: 'GstReturn.Gstr1BlockingIssues' } })),
      );
      createEffectsSut(
        of(
          GstReturnsActions.prepareReturnRequested({
            returnType: 'gstr1',
            period: '2026-10',
            expectedHash: SAMPLE_HASH,
          }),
        ),
      );

      const action = await firstValueFrom(effects.prepareReturn$);
      expect(action).toEqual(
        GstReturnsActions.prepareReturnFailed({
          errorKey: 'apiErrors.gstReturnGstr1BlockingIssues',
        }),
      );
    });

    it('reloads GSTR-1 summary after backfill succeeds', async () => {
      createEffectsSut(
        of(
          GstReturnsActions.backfillOutwardLedgerSucceeded({
            result: { salesProjected: 2, linesWritten: 4, moreRemaining: false },
            returnType: 'gstr1',
            period: '2026-10',
          }),
        ),
      );

      const action = await firstValueFrom(effects.reloadGstr1AfterBackfill$);
      expect(action).toEqual(
        GstReturnsActions.loadGstr1SummaryRequested({
          returnType: 'gstr1',
          period: '2026-10',
        }),
      );
    });
  });

  describe('facade', () => {
    it('dispatches actions and exposes state through signals', () => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideStore(), provideState(gstReturnsFeature)],
      });
      const facade = TestBed.inject(GstReturnsFacade);

      facade.setGstr1ActiveSection('hsnB2b');
      expect(facade.gstr1ActiveSection()).toBe('hsnB2b');

      facade.loadPeriods(2025);
      expect(facade.selectedFiscalYear()).toBe(2025);
      expect(facade.periodsLoading()).toBe(true);
    });
  });
});
