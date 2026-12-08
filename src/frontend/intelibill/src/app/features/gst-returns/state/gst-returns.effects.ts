import { Injectable, inject } from '@angular/core';
import { IbToastService } from '@intelibill/ui';
import { TranslocoService } from '@jsverse/transloco';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { catchError, exhaustMap, map, of, switchMap, tap } from 'rxjs';

import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { createExportOperationKey } from '../../../core/notifications/export-job-retry.util';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { GstReturnsService } from '../services/gst-returns.service';
import { Gstr1Service } from '../services/gstr1.service';
import { GstReturnsActions } from './gst-returns.actions';

@Injectable()
export class GstReturnsEffects {
  private readonly actions$ = inject(Actions);
  private readonly gstReturnsService = inject(GstReturnsService);
  private readonly gstr1Service = inject(Gstr1Service);
  private readonly exportJobs = inject(ExportJobsNotificationSource);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly toast = inject(IbToastService);
  private readonly transloco = inject(TranslocoService);

  readonly loadPeriods$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.loadPeriodsRequested),
      switchMap(({ fiscalYear }) =>
        this.gstReturnsService.getPeriods(fiscalYear).pipe(
          map((overview) => GstReturnsActions.loadPeriodsSucceeded({ overview })),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.loadPeriodsFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.errors.loadPeriodsFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly loadPeriodDetail$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.loadPeriodDetailRequested),
      switchMap(({ returnType, period }) =>
        this.gstReturnsService.getPeriodDetail(returnType, period).pipe(
          map((detail) => GstReturnsActions.loadPeriodDetailSucceeded({ detail })),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.loadPeriodDetailFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.errors.loadDetailFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly prepareReturn$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.prepareReturnRequested),
      exhaustMap(({ returnType, period, expectedHash }) =>
        this.gstReturnsService.prepareReturn(returnType, period, expectedHash).pipe(
          tap(() => {
            this.toast.show(
              'success',
              this.transloco.translate('gstReturns.gstr1.toasts.preparedTitle'),
              this.transloco.translate('gstReturns.gstr1.toasts.preparedDetail'),
            );
          }),
          map((detail) => GstReturnsActions.prepareReturnSucceeded({ detail })),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.prepareReturnFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.errors.prepareFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly fileReturn$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.fileReturnRequested),
      exhaustMap(({ returnType, period, expectedHash, arn, filedOn }) =>
        this.gstReturnsService.fileReturn(returnType, period, { expectedHash, arn, filedOn }).pipe(
          tap(() => {
            this.toast.show(
              'success',
              this.transloco.translate('gstReturns.file.toasts.filedTitle'),
              this.transloco.translate('gstReturns.file.toasts.filedDetail'),
            );
          }),
          map((detail) => GstReturnsActions.fileReturnSucceeded({ detail })),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.fileReturnFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.errors.fileFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly loadGstr1Summary$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.loadGstr1SummaryRequested),
      switchMap(({ returnType, period }) =>
        this.gstr1Service.getSummary(returnType, period).pipe(
          map((summary) => GstReturnsActions.loadGstr1SummarySucceeded({ summary })),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.loadGstr1SummaryFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.gstr1.errors.loadFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly downloadGstr1Export$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.downloadGstr1ExportRequested),
      exhaustMap(({ returnType, period, format }) =>
        this.exportJobs
          .enqueue({
            operationKey: createExportOperationKey(),
            kind: 'Gstr1',
            parameters: { returnType, period, format },
          })
          .pipe(
            map(() =>
              GstReturnsActions.downloadGstr1ExportSucceeded({ format, figuresHash: null }),
            ),
            catchError((error: unknown) =>
              of(
                GstReturnsActions.downloadGstr1ExportFailed({
                  errorKey: this.resolveErrorKey(error, 'gstReturns.gstr1.errors.downloadFailed'),
                }),
              ),
            ),
          ),
      ),
    ),
  );

  readonly backfillOutwardLedger$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.backfillOutwardLedgerRequested),
      exhaustMap(({ returnType, period }) =>
        this.gstr1Service.backfillOutwardLedger().pipe(
          tap((result) => {
            this.toast.show(
              'success',
              this.transloco.translate('gstReturns.gstr1.toasts.backfillTitle'),
              this.transloco.translate('gstReturns.gstr1.toasts.backfillDetail', {
                count: result.salesProjected,
              }),
            );
          }),
          map((result) =>
            GstReturnsActions.backfillOutwardLedgerSucceeded({ result, returnType, period }),
          ),
          catchError((error: unknown) =>
            of(
              GstReturnsActions.backfillOutwardLedgerFailed({
                errorKey: this.resolveErrorKey(error, 'gstReturns.gstr1.errors.backfillFailed'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly reloadGstr1AfterBackfill$ = createEffect(() =>
    this.actions$.pipe(
      ofType(GstReturnsActions.backfillOutwardLedgerSucceeded),
      map(({ returnType, period }) =>
        GstReturnsActions.loadGstr1SummaryRequested({ returnType, period }),
      ),
    ),
  );

  private resolveErrorKey(error: unknown, fallbackKey: string): string {
    return this.apiErrors.resolve(error, { fallbackKey }).messageKey;
  }
}
