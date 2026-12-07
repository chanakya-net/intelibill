import { createSelector } from '@ngrx/store';

import { gstReturnsFeature } from './gst-returns.reducer';

export const selectGstReturnsPeriodsSlice = gstReturnsFeature.selectPeriods;
export const selectGstr1Slice = gstReturnsFeature.selectGstr1;

export const selectSelectedFiscalYear = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.selectedFiscalYear,
);

export const selectPeriodsOverview = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.overview,
);

export const selectPeriodsList = createSelector(
  selectPeriodsOverview,
  (overview) => overview?.periods ?? [],
);

export const selectIsGstApplicable = createSelector(
  selectPeriodsOverview,
  (overview) => overview?.applicable ?? true,
);

export const selectPeriodDetail = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.detail,
);

export const selectPeriodsLoading = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.loading,
);

export const selectPeriodDetailLoading = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.detailLoading,
);

export const selectPeriodsSubmitting = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.submitting,
);

export const selectPeriodsErrorKey = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.errorKey,
);

export const selectPeriodsLastAction = createSelector(
  selectGstReturnsPeriodsSlice,
  (periods) => periods.lastAction,
);

export const selectGstr1ReturnType = createSelector(
  selectGstr1Slice,
  (gstr1) => gstr1.returnType,
);

export const selectGstr1Period = createSelector(selectGstr1Slice, (gstr1) => gstr1.period);

export const selectGstr1Summary = createSelector(selectGstr1Slice, (gstr1) => gstr1.summary);

export const selectGstr1ActiveSection = createSelector(
  selectGstr1Slice,
  (gstr1) => gstr1.activeSection,
);

export const selectGstr1Loading = createSelector(selectGstr1Slice, (gstr1) => gstr1.loading);

export const selectGstr1DownloadingFormat = createSelector(
  selectGstr1Slice,
  (gstr1) => gstr1.downloadingFormat,
);

export const selectGstr1Backfilling = createSelector(
  selectGstr1Slice,
  (gstr1) => gstr1.backfilling,
);

export const selectGstr1ErrorKey = createSelector(selectGstr1Slice, (gstr1) => gstr1.errorKey);

export const selectGstr1HasBlockingIssues = createSelector(selectGstr1Summary, (summary) =>
  Boolean(summary?.checklist.some((item) => item.severity === 'Blocking')),
);

export const selectGstr1BlockingCount = createSelector(
  selectGstr1Summary,
  (summary) => summary?.checklist.filter((item) => item.severity === 'Blocking').length ?? 0,
);
