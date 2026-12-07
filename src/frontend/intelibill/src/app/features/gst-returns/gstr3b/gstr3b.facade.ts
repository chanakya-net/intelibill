import { DestroyRef, inject, Injectable } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Store } from '@ngrx/store';
import { firstValueFrom, type Observable, takeUntil } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import { readBlobProblem } from '../../../shared/utils/blob-problem.util';
import { Gstr3bApi } from './gstr3b-api.service';
import type { Gstr3bAdjustmentInput, Gstr3bExportFormat, Gstr3bView } from './gstr3b.models';
import { gstr3bActions, gstr3bFeature } from './gstr3b.state';

const ERROR_CODES = {
  'Gstr3b.ShopNotRegular': 'gstReturns.overview.notApplicableDescription',
  'GstReturn.NotApplicable': 'gstReturns.overview.notApplicableDescription',
  'Gstr3b.AdjustmentAlreadyReversed': 'gstReturns.gstr3b.errors.alreadyReversed',
  'GstReturn.AlreadyFiled': 'gstReturns.gstr3b.errors.alreadyFiled',
  'Gstr3b.ExportFiledUnavailable': 'gstReturns.gstr3b.errors.filedUnavailable',
};

@Injectable()
export class Gstr3bFacade {
  private readonly store = inject(Store);
  private readonly shop = inject(ShopContextService);
  private readonly api = inject(Gstr3bApi);
  private readonly errors = inject(ApiErrorMessageService);
  private readonly downloadService = inject(BlobDownloadService);
  private readonly destroy = inject(DestroyRef);

  readonly state = this.store.selectSignal(gstr3bFeature.selectGstr3bState);

  async load(period: string): Promise<void> {
    const scope = this.shop.scope();
    if (!scope?.shopId || this.shop.dataRestricted()) return;
    const requestId = crypto.randomUUID();
    this.store.dispatch(gstr3bActions.load({ period, requestId }));
    try {
      const worksheet = await firstValueFrom(this.untilScopeChanges(this.api.worksheet(scope, period)));
      this.store.dispatch(gstr3bActions.loadSucceeded({ requestId, worksheet }));
    } catch (error: unknown) {
      const key = this.resolveError(error, 'gstReturns.gstr3b.errors.load');
      this.store.dispatch(gstr3bActions.loadFailed({ requestId, error: key }));
    }
  }

  reset(): void {
    this.store.dispatch(gstr3bActions.reset());
  }

  selectView(view: Gstr3bView): void {
    this.store.dispatch(gstr3bActions.selectView({ view }));
  }

  clearOperationError(): void {
    this.store.dispatch(gstr3bActions.clearOperationError());
  }

  download(format: Gstr3bExportFormat): Promise<boolean> {
    const view = this.state().view;
    if (view === 'prepared') return Promise.resolve(false);
    return this.run((scope, period) => this.api.export(scope, period, view, format), format);
  }

  record(operationId: string, adjustment: Gstr3bAdjustmentInput): Promise<boolean> {
    return this.run((scope, period) => this.api.record(scope, period, operationId, adjustment), null);
  }

  reverse(operationId: string, adjustmentId: string, reason: string): Promise<boolean> {
    return this.run((scope) => this.api.reverse(scope, adjustmentId, operationId, reason), null);
  }

  private async run(
    send: (scope: ShopScope, period: string) => Observable<unknown>,
    format: Gstr3bExportFormat | null,
  ): Promise<boolean> {
    const scope = this.shop.scope();
    const { period, operationId: active, view } = this.state();
    if (!scope?.shopId || this.shop.dataRestricted() || !period || active) return false;
    const operationId = crypto.randomUUID();
    const mutation = format ? undefined : this.shop.beginMutation();
    this.store.dispatch(gstr3bActions.operationStarted({ operationId, format }));
    let errorKey = '';
    try {
      const value = await firstValueFrom(this.untilScopeChanges(send(scope, period)));
      if (scope !== this.shop.scope() || period !== this.state().period) return false;
      if (format && value instanceof Blob) this.downloadService.download(value, `GSTR-3B_${period}_${view}.${format}`);
      if (!format) await this.load(period);
      return true;
    } catch (error: unknown) {
      const fallback = format ? 'gstReturns.gstr3b.errors.download' : 'gstReturns.gstr3b.errors.write';
      errorKey = this.resolveError(await readBlobProblem(error), fallback);
      return false;
    } finally {
      mutation?.release();
      this.store.dispatch(gstr3bActions.operationFinished({ operationId, error: errorKey }));
    }
  }

  private untilScopeChanges<T>(request: Observable<T>): Observable<T> {
    return request.pipe(takeUntil(this.shop.changes$), takeUntilDestroyed(this.destroy));
  }

  private resolveError(error: unknown, fallbackKey: string): string {
    return this.errors.resolve(error, { fallbackKey, codeMap: ERROR_CODES }).messageKey;
  }
}
