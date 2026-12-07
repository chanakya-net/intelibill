import { createFeature, createReducer, on } from '@ngrx/store';

import {
  currentIndianFiscalYear,
  defaultGstPeriodMonth,
  toGstReturnSlug,
  type GstReturnPeriodDetailDto,
  type GstReturnPeriodSummaryDto,
  type GstReturnPeriodsOverviewDto,
  type Gstr1ExportFormat,
  type Gstr1ReturnSlug,
  type Gstr1SectionId,
  type Gstr1SummaryDto,
} from '../services/gst-returns.models';
import { GstReturnsActions } from './gst-returns.actions';

export const gstReturnsFeatureKey = 'gstReturns';

export interface GstReturnPeriodsSlice {
  readonly selectedFiscalYear: number;
  readonly overview: GstReturnPeriodsOverviewDto | null;
  readonly detail: GstReturnPeriodDetailDto | null;
  readonly loading: boolean;
  readonly detailLoading: boolean;
  readonly submitting: boolean;
  readonly errorKey: string;
  readonly lastAction: 'prepared' | 'filed' | null;
}

export interface Gstr1Slice {
  readonly returnType: Gstr1ReturnSlug;
  readonly period: string;
  readonly summary: Gstr1SummaryDto | null;
  readonly activeSection: Gstr1SectionId;
  readonly loading: boolean;
  readonly downloadingFormat: Gstr1ExportFormat | null;
  readonly backfilling: boolean;
  readonly lastDownloadHash: string | null;
  readonly errorKey: string;
}

export interface GstReturnsState {
  readonly periods: GstReturnPeriodsSlice;
  readonly gstr1: Gstr1Slice;
}

export const initialGstReturnsState: GstReturnsState = {
  periods: {
    selectedFiscalYear: currentIndianFiscalYear(),
    overview: null,
    detail: null,
    loading: false,
    detailLoading: false,
    submitting: false,
    errorKey: '',
    lastAction: null,
  },
  gstr1: {
    returnType: 'gstr1',
    period: defaultGstPeriodMonth(),
    summary: null,
    activeSection: 'b2b',
    loading: false,
    downloadingFormat: null,
    backfilling: false,
    lastDownloadHash: null,
    errorKey: '',
  },
};

function mergePeriodUpdate(
  overview: GstReturnPeriodsOverviewDto | null,
  detail: GstReturnPeriodDetailDto,
): GstReturnPeriodsOverviewDto | null {
  if (!overview) {
    return null;
  }
  const updatedRow: GstReturnPeriodSummaryDto = {
    returnType: detail.returnType,
    periodKind: detail.periodKind,
    period: detail.period,
    periodStart: detail.periodStart,
    periodEnd: detail.periodEnd,
    status: detail.status,
    preparedAt: detail.preparedAt,
    preparedHash: detail.preparedHash,
    filedAt: detail.filedAt,
    filedOn: detail.filedOn,
    arn: detail.arn,
    filedHash: detail.filedHash,
    carriedForwardCount: detail.carriedForwardCount,
  };
  let replaced = false;
  const nextPeriods = overview.periods.map((item) => {
    if (item.returnType === detail.returnType && item.period === detail.period) {
      replaced = true;
      return updatedRow;
    }
    return item;
  });
  return {
    ...overview,
    periods: replaced ? nextPeriods : [...nextPeriods, updatedRow],
  };
}

function mergeSummaryStatus(
  summary: Gstr1SummaryDto | null,
  detail: GstReturnPeriodDetailDto,
): Gstr1SummaryDto | null {
  if (!summary) {
    return null;
  }
  if (
    toGstReturnSlug(summary.returnType) !== toGstReturnSlug(detail.returnType) ||
    summary.period !== detail.period
  ) {
    return summary;
  }
  return {
    ...summary,
    status: detail.status,
    preparedAt: detail.preparedAt,
    preparedHash: detail.preparedHash,
    filedAt: detail.filedAt,
    filedOn: detail.filedOn,
    arn: detail.arn,
    figuresHash: detail.filedHash ?? detail.preparedHash ?? summary.figuresHash,
  };
}

export const gstReturnsReducer = createReducer(
  initialGstReturnsState,

  on(GstReturnsActions.loadPeriodsRequested, (state, { fiscalYear }) => ({
    ...state,
    periods: {
      ...state.periods,
      selectedFiscalYear: fiscalYear,
      loading: true,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.loadPeriodsSucceeded, (state, { overview }) => ({
    ...state,
    periods: {
      ...state.periods,
      selectedFiscalYear: overview.fiscalYear,
      overview,
      loading: false,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.loadPeriodsFailed, (state, { errorKey }) => ({
    ...state,
    periods: {
      ...state.periods,
      loading: false,
      errorKey,
    },
  })),

  on(GstReturnsActions.loadPeriodDetailRequested, (state) => ({
    ...state,
    periods: {
      ...state.periods,
      detailLoading: true,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.loadPeriodDetailSucceeded, (state, { detail }) => ({
    ...state,
    periods: {
      ...state.periods,
      detail,
      detailLoading: false,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.loadPeriodDetailFailed, (state, { errorKey }) => ({
    ...state,
    periods: {
      ...state.periods,
      detailLoading: false,
      errorKey,
    },
  })),

  on(GstReturnsActions.prepareReturnRequested, (state) => ({
    ...state,
    periods: {
      ...state.periods,
      submitting: true,
      errorKey: '',
      lastAction: null,
    },
  })),
  on(GstReturnsActions.prepareReturnSucceeded, (state, { detail }) => ({
    ...state,
    periods: {
      ...state.periods,
      overview: mergePeriodUpdate(state.periods.overview, detail),
      detail,
      submitting: false,
      errorKey: '',
      lastAction: 'prepared',
    },
    gstr1: {
      ...state.gstr1,
      summary: mergeSummaryStatus(state.gstr1.summary, detail),
    },
  })),
  on(GstReturnsActions.prepareReturnFailed, (state, { errorKey }) => ({
    ...state,
    periods: {
      ...state.periods,
      submitting: false,
      errorKey,
      lastAction: null,
    },
  })),

  on(GstReturnsActions.fileReturnRequested, (state) => ({
    ...state,
    periods: {
      ...state.periods,
      submitting: true,
      errorKey: '',
      lastAction: null,
    },
  })),
  on(GstReturnsActions.fileReturnSucceeded, (state, { detail }) => ({
    ...state,
    periods: {
      ...state.periods,
      overview: mergePeriodUpdate(state.periods.overview, detail),
      detail,
      submitting: false,
      errorKey: '',
      lastAction: 'filed',
    },
    gstr1: {
      ...state.gstr1,
      summary: mergeSummaryStatus(state.gstr1.summary, detail),
    },
  })),
  on(GstReturnsActions.fileReturnFailed, (state, { errorKey }) => ({
    ...state,
    periods: {
      ...state.periods,
      submitting: false,
      errorKey,
      lastAction: null,
    },
  })),

  on(GstReturnsActions.clearPeriodsFeedback, (state) => ({
    ...state,
    periods: {
      ...state.periods,
      errorKey: '',
      lastAction: null,
    },
  })),

  on(GstReturnsActions.loadGstr1SummaryRequested, (state, { returnType, period }) => {
    // A reload of the same return keeps its figures on screen; another period's figures must never stand in
    // for this one's, even when its load fails.
    const sameReturn = state.gstr1.returnType === returnType && state.gstr1.period === period;
    return {
      ...state,
      gstr1: {
        ...state.gstr1,
        returnType,
        period,
        summary: sameReturn ? state.gstr1.summary : null,
        loading: true,
        errorKey: '',
      },
    };
  }),
  on(GstReturnsActions.loadGstr1SummarySucceeded, (state, { summary }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      returnType: toGstReturnSlug(summary.returnType) === 'iff' ? 'iff' : 'gstr1',
      period: summary.period,
      summary,
      loading: false,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.loadGstr1SummaryFailed, (state, { errorKey }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      loading: false,
      errorKey,
    },
  })),

  on(GstReturnsActions.setGstr1ActiveSection, (state, { section }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      activeSection: section,
    },
  })),

  on(GstReturnsActions.downloadGstr1ExportRequested, (state, { format }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      downloadingFormat: format,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.downloadGstr1ExportSucceeded, (state, { figuresHash }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      downloadingFormat: null,
      lastDownloadHash: figuresHash ?? state.gstr1.lastDownloadHash,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.downloadGstr1ExportFailed, (state, { errorKey }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      downloadingFormat: null,
      errorKey,
    },
  })),

  on(GstReturnsActions.backfillOutwardLedgerRequested, (state) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      backfilling: true,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.backfillOutwardLedgerSucceeded, (state) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      backfilling: false,
      errorKey: '',
    },
  })),
  on(GstReturnsActions.backfillOutwardLedgerFailed, (state, { errorKey }) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      backfilling: false,
      errorKey,
    },
  })),

  on(GstReturnsActions.clearGstr1Error, (state) => ({
    ...state,
    gstr1: {
      ...state.gstr1,
      errorKey: '',
    },
  })),
);

export const gstReturnsFeature = createFeature({
  name: gstReturnsFeatureKey,
  reducer: gstReturnsReducer,
});
