import { Injectable, inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { EMPTY, catchError, filter, groupBy, map, mergeMap, of, switchMap, timer, type Observable } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { SupplierBillService } from '../services/supplier-bill.service';
import { SupplierBillRead, type BillReadQuery, type BillReadValues } from './supplier-bill-read.actions';

@Injectable()
export class SupplierBillEffects {
  private readonly actions = inject(Actions);
  private readonly api = inject(SupplierBillService);
  private readonly context = inject(ShopContextService);
  private readonly errors = inject(ApiErrorMessageService);

  readonly read = createEffect(() =>
    this.actions.pipe(
      ofType(SupplierBillRead.load),
      groupBy(({ kind }) => kind),
      mergeMap((requests) => requests.pipe(switchMap((action) => this.run(action)))),
    ),
  );

  private run(action: ReturnType<typeof SupplierBillRead.load>) {
    const { scope, kind, requestId } = action;
    if (!this.context.isCurrent(scope)) return EMPTY;

    return this.query(scope, action).pipe(
      map((value) => SupplierBillRead.loaded({ kind, requestId, value })),
      catchError((error: unknown) => {
        const errorKey = this.errors.resolve(error, { fallbackKey: 'supplierBills.errors.loadFailed' }).messageKey;
        return of(SupplierBillRead.failed({ kind, requestId, errorKey }));
      }),
      filter(() => this.context.isCurrent(scope) && this.context.epoch() === scope.epoch),
    );
  }

  private query(scope: ShopScope, action: BillReadQuery): Observable<BillReadValues[keyof BillReadValues]> {
    switch (action.kind) {
      case 'list':
      case 'invoices': return this.api.list(scope, action.query);
      case 'detail': return this.api.detail(scope, action.query);
      case 'lots':
      case 'seedLots': return action.query ? this.api.lots(scope, action.query) : of({ items: [], nextCursor: null });
      case 'suppliers': return this.api.suppliers(scope);
      case 'preview': {
        const request = action.query;
        return request ? timer(250).pipe(switchMap(() => this.api.preview(scope, request))) : of(null);
      }
    }
  }
}
