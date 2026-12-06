import { createActionGroup, emptyProps, props } from '@ngrx/store';

import type {
  GstOutwardBackfillResultDto,
  GstReturnPeriodDetailDto,
  GstReturnPeriodsOverviewDto,
  GstReturnSlug,
  Gstr1ExportFormat,
  Gstr1ReturnSlug,
  Gstr1SectionId,
  Gstr1SummaryDto,
} from '../services/gst-returns.models';

export const GstReturnsActions = createActionGroup({
  source: 'GST Returns',
  events: {
    'Load Periods Requested': props<{ readonly fiscalYear: number }>(),
    'Load Periods Succeeded': props<{ readonly overview: GstReturnPeriodsOverviewDto }>(),
    'Load Periods Failed': props<{ readonly errorKey: string }>(),

    'Load Period Detail Requested': props<{
      readonly returnType: GstReturnSlug;
      readonly period: string;
    }>(),
    'Load Period Detail Succeeded': props<{ readonly detail: GstReturnPeriodDetailDto }>(),
    'Load Period Detail Failed': props<{ readonly errorKey: string }>(),

    'Prepare Return Requested': props<{
      readonly returnType: GstReturnSlug;
      readonly period: string;
      readonly expectedHash: string;
    }>(),
    'Prepare Return Succeeded': props<{ readonly detail: GstReturnPeriodDetailDto }>(),
    'Prepare Return Failed': props<{ readonly errorKey: string }>(),

    'File Return Requested': props<{
      readonly returnType: GstReturnSlug;
      readonly period: string;
      readonly expectedHash: string;
      readonly arn: string;
      readonly filedOn: string;
    }>(),
    'File Return Succeeded': props<{ readonly detail: GstReturnPeriodDetailDto }>(),
    'File Return Failed': props<{ readonly errorKey: string }>(),

    'Clear Periods Feedback': emptyProps(),

    'Load Gstr1 Summary Requested': props<{
      readonly returnType: Gstr1ReturnSlug;
      readonly period: string;
    }>(),
    'Load Gstr1 Summary Succeeded': props<{ readonly summary: Gstr1SummaryDto }>(),
    'Load Gstr1 Summary Failed': props<{ readonly errorKey: string }>(),

    'Set Gstr1 Active Section': props<{ readonly section: Gstr1SectionId }>(),

    'Download Gstr1 Export Requested': props<{
      readonly returnType: Gstr1ReturnSlug;
      readonly period: string;
      readonly format: Gstr1ExportFormat;
    }>(),
    'Download Gstr1 Export Succeeded': props<{
      readonly format: Gstr1ExportFormat;
      readonly figuresHash: string | null;
    }>(),
    'Download Gstr1 Export Failed': props<{ readonly errorKey: string }>(),

    'Backfill Outward Ledger Requested': props<{
      readonly returnType: Gstr1ReturnSlug;
      readonly period: string;
    }>(),
    'Backfill Outward Ledger Succeeded': props<{
      readonly result: GstOutwardBackfillResultDto;
      readonly returnType: Gstr1ReturnSlug;
      readonly period: string;
    }>(),
    'Backfill Outward Ledger Failed': props<{ readonly errorKey: string }>(),

    'Clear Gstr1 Error': emptyProps(),
  },
});
