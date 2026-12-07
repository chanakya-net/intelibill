import { Injectable, inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { HttpErrorResponse } from '@angular/common/http';
import { EMPTY, type Observable, catchError, filter, groupBy, map, mergeMap, of, switchMap, takeUntil } from 'rxjs';

import { ShopContextActions } from '../../../core/context/shop-context.actions';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { hasProblemCode } from '../../../shared/utils/problem-code.util';
import { Gstr2bApi } from './gstr2b-api.service';
import { GSTR2B_ERROR_CODES } from './gstr2b.errors';
import { gstr2bActions, type ReadRequest, type ReadResult } from './gstr2b.state';

@Injectable()
export class Gstr2bEffects {
  private readonly actions = inject(Actions);
  private readonly shop = inject(ShopContextService);
  private readonly api = inject(Gstr2bApi);
  private readonly errors = inject(ApiErrorMessageService);

  readonly read = createEffect(() => this.actions.pipe(
    ofType(gstr2bActions.read),
    map(({ request }) => request),
    groupBy(({ kind }) => kind),
    mergeMap((requests) => requests.pipe(switchMap((request) => this.runRead(request)))),
  ));

  private runRead(request: ReadRequest) {
    const { id, kind, scope } = request;
    if (scope !== this.shop.scope()) return EMPTY;
    return this.response(request).pipe(
      filter(() => scope === this.shop.scope()),
      map((result) => result.kind === 'detail' && result.value.period !== request.period
        ? gstr2bActions.readFailure({ id, kind, error: 'apiErrors.gstr2b.CaseNotFound' })
        : gstr2bActions.readSuccess({ id, result })),
      catchError((error: unknown) => {
        if ((kind === 'matches' || kind === 'cases') && error instanceof HttpErrorResponse
          && hasProblemCode(error, 'Gstr2b.NotImported')) {
          return of(gstr2bActions.readSuccess({ id, result: {
            kind, value: { items: [], total: 0, page: 1, pageSize: 25 },
          } }));
        }
        const { messageKey } = this.errors.resolve(error, {
          fallbackKey: 'gstReturns.gstr2b.readFailed',
          codeMap: GSTR2B_ERROR_CODES,
        });
        return of(gstr2bActions.readFailure({ id, kind, error: messageKey }));
      }),
      takeUntil(this.actions.pipe(ofType(ShopContextActions.scopeChanged, gstr2bActions.selectPeriod))),
    );
  }

  private response(request: ReadRequest): Observable<ReadResult> {
    const { scope, period } = request;
    switch (request.kind) {
      case 'summary': return this.api.summary(scope, period).pipe(map((value) => ({ kind: 'summary' as const, value })));
      case 'imports': return this.api.imports(scope, period).pipe(map((value) => ({ kind: 'imports' as const, value })));
      case 'matches':
        return this.api.matches(scope, period, request.query).pipe(map((value) => ({ kind: 'matches' as const, value })));
      case 'cases':
        return this.api.cases(scope, period, request.query).pipe(map((value) => ({ kind: 'cases' as const, value })));
      case 'detail':
        return this.api.caseDetail(scope, request.caseId).pipe(map((value) => ({ kind: 'detail' as const, value })));
    }
  }
}
