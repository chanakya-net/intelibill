import { Injectable, inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { EMPTY, catchError, filter, map, of, switchMap } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { AuditApiService } from '../services/audit-api.service';
import { AuditActions } from './audit.actions';
import { buildAuditEventsQuery, isAuditWindowExceededError } from './audit.models';

@Injectable()
export class AuditEffects {
  private readonly actions = inject(Actions);
  private readonly api = inject(AuditApiService);
  private readonly context = inject(ShopContextService);
  private readonly errors = inject(ApiErrorMessageService);

  readonly loadEvents = createEffect(() =>
    this.actions.pipe(
      ofType(AuditActions.loadEvents),
      switchMap((action) => {
        const { scope, requestId, filters, cursor, append } = action;
        if (!this.context.isCurrent(scope)) {
          return EMPTY;
        }
        const query = buildAuditEventsQuery(filters, cursor);
        return this.api.listEvents(scope, query).pipe(
          map((response) =>
            AuditActions.loadEventsSucceeded({ requestId, response, append }),
          ),
          catchError((error: unknown) => {
            const windowExceeded = isAuditWindowExceededError(error);
            const errorKey = this.errors.resolve(error, {
              fallbackKey: 'audit.errors.loadFailed',
            }).messageKey;
            return of(
              AuditActions.loadEventsFailed({
                requestId,
                errorKey,
                windowExceeded,
                append,
              }),
            );
          }),
          filter(() => this.context.isCurrent(scope) && this.context.epoch() === scope.epoch),
        );
      }),
    ),
  );

  readonly loadActors = createEffect(() =>
    this.actions.pipe(
      ofType(AuditActions.loadActors),
      switchMap(({ scope, requestId }) => {
        if (!this.context.isCurrent(scope)) {
          return EMPTY;
        }
        return this.api.listActors(scope).pipe(
          map((actors) => AuditActions.loadActorsSucceeded({ requestId, actors })),
          catchError(() => of(AuditActions.loadActorsFailed({ requestId }))),
          filter(() => this.context.isCurrent(scope) && this.context.epoch() === scope.epoch),
        );
      }),
    ),
  );
}
