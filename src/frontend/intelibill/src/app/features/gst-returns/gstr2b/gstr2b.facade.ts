import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { firstValueFrom, type Observable, takeUntil, tap } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { createExportOperationKey } from '../../../core/notifications/export-job-retry.util';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { readBlobProblem } from '../../../shared/utils/blob-problem.util';
import { Gstr2bApi } from './gstr2b-api.service';
import { GSTR2B_ERROR_CODES } from './gstr2b.errors';
import type { CaseActionRequest, ExportKind, Query } from './gstr2b.models';
import { gstr2bActions, gstr2bFeature, type ReadRequest } from './gstr2b.state';
import { gstr2bOperationId, prepareGstr2bImport, settleGstr2bUpload } from './gstr2b-upload';

@Injectable()
export class Gstr2bFacade {
  private readonly store = inject(Store);
  private readonly shop = inject(ShopContextService);
  private readonly api = inject(Gstr2bApi);
  private readonly exportJobs = inject(ExportJobsNotificationSource);
  private readonly errors = inject(ApiErrorMessageService);
  private writing: ShopScope | null = null;
  readonly state = this.store.selectSignal(gstr2bFeature.selectGstr2bState);

  selectPeriod(period: string): void {
    if (!/^\d{4}-(0[1-9]|1[0-2])$/.test(period)) return;
    if (this.state().period !== period) this.store.dispatch(gstr2bActions.selectPeriod({ period }));
    this.refresh();
  }

  selectCase(caseId: string): void {
    if (this.state().caseId !== caseId) this.store.dispatch(gstr2bActions.selectCase({ caseId }));
    if (caseId) this.read({ kind: 'detail', caseId });
  }

  page(kind: 'matches' | 'cases', query: Query): void {
    this.read({ kind, query });
  }

  refresh(): void {
    const state = this.state();
    this.read({ kind: 'summary' });
    this.read({ kind: 'imports' });
    this.page('matches', state.matchesQuery);
    this.page('cases', state.casesQuery);
    if (state.caseId) this.selectCase(state.caseId);
  }

  upload(raw: string): Promise<boolean> {
    const currentImportId = this.state().summary.value?.currentImport?.id ?? null;
    return this.write(async (scope, period) => {
      const intent = await prepareGstr2bImport(localStorage, scope, period, currentImportId, raw);
      return this.api.upload(scope, intent.body).pipe(tap({
        next: () => settleGstr2bUpload(localStorage, intent),
        error: (error: unknown) => {
          if (definitiveUploadRefusal(error)) settleGstr2bUpload(localStorage, intent);
        },
      }));
    });
  }

  rematch(): Promise<boolean> {
    const current = this.state().summary.value?.currentImport;
    if (!current) return Promise.resolve(false);
    return this.write(async (scope, period) => {
      const key = await gstr2bOperationId(scope, ['rematch', period, current.id, current.lastMatchedAt]);
      return this.api.rematch(scope, period, key);
    });
  }

  caseAction(id: string, body: CaseActionRequest): Promise<boolean> {
    return this.write(async (scope) => {
      const key = await gstr2bOperationId(scope, ['case', id, body]);
      return this.api.caseAction(scope, id, body, key);
    });
  }

  export(kind: ExportKind): Promise<boolean> {
    return this.write(
      (scope, period) =>
        this.exportJobs.enqueue(
          {
            operationKey: createExportOperationKey(),
            kind: 'Gstr2b',
            parameters: { period, kind, format: 'xlsx' },
          },
          scope,
        ),
      () => undefined,
    );
  }

  private read(
    part: { kind: 'summary' | 'imports' } | { kind: 'matches' | 'cases'; query: Query } | { kind: 'detail'; caseId: string },
  ): void {
    const scope = this.shop.scope();
    const { period } = this.state();
    if (!scope?.shopId || !period || this.shop.dataRestricted()) return;
    const request: ReadRequest = { ...part, scope, period, id: crypto.randomUUID() };
    this.store.dispatch(gstr2bActions.read({ request }));
  }

  // eslint-disable-next-line complexity -- Keep stale-scope checks around each stage of the filing write.
  private async write(
    send: (scope: ShopScope, period: string) => Promise<Observable<unknown>> | Observable<unknown>,
    downloaded?: (value: unknown, period: string) => void,
  ): Promise<boolean> {
    const scope = this.shop.scope();
    const { period, writeBusy } = this.state();
    if (!scope?.shopId || !period || writeBusy || this.writing === scope || this.shop.dataRestricted()) return false;

    this.writing = scope;

    const mutation = downloaded ? undefined : this.shop.beginMutation();
    this.store.dispatch(gstr2bActions.writeStarted({ period }));
    let errorKey = '';
    try {
      const request = await send(scope, period);
      if (scope !== this.shop.scope()) return false;
      const value = await firstValueFrom(request.pipe(takeUntil(this.shop.changes$)));
      if (scope !== this.shop.scope() || period !== this.state().period) return false;
      if (downloaded) downloaded(value, period);
      else this.refresh();
      return true;
    } catch (error: unknown) {
      // A refused export answers with its problem body as a Blob.
      const problem = await readBlobProblem(error);
      errorKey = error instanceof HttpErrorResponse && error.status === 413
        ? 'gstReturns.gstr2b.upload.tooLarge'
        : this.errors.resolve(problem, { fallbackKey: 'gstReturns.gstr2b.writeFailed', codeMap: GSTR2B_ERROR_CODES }).messageKey;
      return false;
    } finally {
      mutation?.release();
      if (this.writing === scope) this.writing = null;
      if (scope === this.shop.scope()) this.store.dispatch(gstr2bActions.writeFinished({ period, error: errorKey }));
    }
  }
}


function definitiveUploadRefusal(error: unknown): boolean {
  return error instanceof HttpErrorResponse && [400, 401, 403, 404, 413, 422].includes(error.status);
}
