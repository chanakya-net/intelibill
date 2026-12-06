import { Injectable, inject } from '@angular/core';
import { Store } from '@ngrx/store';

import type {
  GstReturnSlug,
  Gstr1ExportFormat,
  Gstr1ReturnSlug,
  Gstr1SectionId,
} from '../services/gst-returns.models';
import { GstReturnsActions } from './gst-returns.actions';
import {
  selectGstr1ActiveSection,
  selectGstr1Backfilling,
  selectGstr1BlockingCount,
  selectGstr1DownloadingFormat,
  selectGstr1ErrorKey,
  selectGstr1HasBlockingIssues,
  selectGstr1Loading,
  selectGstr1Period,
  selectGstr1ReturnType,
  selectGstr1Summary,
  selectIsGstApplicable,
  selectPeriodDetail,
  selectPeriodDetailLoading,
  selectPeriodsErrorKey,
  selectPeriodsLastAction,
  selectPeriodsList,
  selectPeriodsLoading,
  selectPeriodsOverview,
  selectPeriodsSubmitting,
  selectSelectedFiscalYear,
} from './gst-returns.selectors';

@Injectable({ providedIn: 'root' })
export class GstReturnsFacade {
  private readonly store = inject(Store);

  readonly selectedFiscalYear = this.store.selectSignal(selectSelectedFiscalYear);
  readonly periodsOverview = this.store.selectSignal(selectPeriodsOverview);
  readonly periods = this.store.selectSignal(selectPeriodsList);
  readonly isGstApplicable = this.store.selectSignal(selectIsGstApplicable);
  readonly periodDetail = this.store.selectSignal(selectPeriodDetail);
  readonly periodsLoading = this.store.selectSignal(selectPeriodsLoading);
  readonly periodDetailLoading = this.store.selectSignal(selectPeriodDetailLoading);
  readonly submitting = this.store.selectSignal(selectPeriodsSubmitting);
  readonly periodsErrorKey = this.store.selectSignal(selectPeriodsErrorKey);
  readonly periodsLastAction = this.store.selectSignal(selectPeriodsLastAction);

  readonly gstr1ReturnType = this.store.selectSignal(selectGstr1ReturnType);
  readonly gstr1Period = this.store.selectSignal(selectGstr1Period);
  readonly gstr1Summary = this.store.selectSignal(selectGstr1Summary);
  readonly gstr1ActiveSection = this.store.selectSignal(selectGstr1ActiveSection);
  readonly gstr1Loading = this.store.selectSignal(selectGstr1Loading);
  readonly gstr1DownloadingFormat = this.store.selectSignal(selectGstr1DownloadingFormat);
  readonly gstr1Backfilling = this.store.selectSignal(selectGstr1Backfilling);
  readonly gstr1ErrorKey = this.store.selectSignal(selectGstr1ErrorKey);
  readonly gstr1HasBlockingIssues = this.store.selectSignal(selectGstr1HasBlockingIssues);
  readonly gstr1BlockingCount = this.store.selectSignal(selectGstr1BlockingCount);

  loadPeriods(fiscalYear: number): void {
    this.store.dispatch(GstReturnsActions.loadPeriodsRequested({ fiscalYear }));
  }

  loadPeriodDetail(returnType: GstReturnSlug, period: string): void {
    this.store.dispatch(GstReturnsActions.loadPeriodDetailRequested({ returnType, period }));
  }

  prepareReturn(returnType: GstReturnSlug, period: string, expectedHash: string): void {
    this.store.dispatch(
      GstReturnsActions.prepareReturnRequested({ returnType, period, expectedHash }),
    );
  }

  fileReturn(payload: {
    readonly returnType: GstReturnSlug;
    readonly period: string;
    readonly expectedHash: string;
    readonly arn: string;
    readonly filedOn: string;
  }): void {
    this.store.dispatch(GstReturnsActions.fileReturnRequested(payload));
  }

  clearPeriodsFeedback(): void {
    this.store.dispatch(GstReturnsActions.clearPeriodsFeedback());
  }

  loadGstr1Summary(returnType: Gstr1ReturnSlug, period: string): void {
    this.store.dispatch(GstReturnsActions.loadGstr1SummaryRequested({ returnType, period }));
  }

  setGstr1ActiveSection(section: Gstr1SectionId): void {
    this.store.dispatch(GstReturnsActions.setGstr1ActiveSection({ section }));
  }

  downloadGstr1Export(
    returnType: Gstr1ReturnSlug,
    period: string,
    format: Gstr1ExportFormat,
  ): void {
    this.store.dispatch(
      GstReturnsActions.downloadGstr1ExportRequested({ returnType, period, format }),
    );
  }

  backfillOutwardLedger(returnType: Gstr1ReturnSlug, period: string): void {
    this.store.dispatch(
      GstReturnsActions.backfillOutwardLedgerRequested({ returnType, period }),
    );
  }

  clearGstr1Error(): void {
    this.store.dispatch(GstReturnsActions.clearGstr1Error());
  }
}
