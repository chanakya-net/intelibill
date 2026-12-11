import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideMockActions } from '@ngrx/effects/testing';
import type { Observable } from 'rxjs';
import { Subject, firstValueFrom, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { AuditApiService } from '../services/audit-api.service';
import { AuditActions } from './audit.actions';
import { AuditEffects } from './audit.effects';
import { EMPTY_AUDIT_FILTERS } from './audit.models';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AuditEffects', () => {
  const scope: ShopScope = { userId: 'user-1', shopId: 'shop-1', epoch: 1 };

  function createSut(options: { isCurrent?: boolean; epoch?: number } = {}) {
    let isCurrent = options.isCurrent ?? true;
    let currentEpoch = options.epoch ?? 1;
    const actions$ = new Subject<ReturnType<typeof AuditActions.loadEvents | typeof AuditActions.loadActors>>();

    const api = {
      listEvents: vi.fn(() => of({ items: [], nextCursor: null, searchWindowDays: 7 })),
      listActors: vi.fn(() => of([{ userId: 'user-1', displayName: 'Owner', role: 'Owner' }])),
    };

    TestBed.configureTestingModule({
      providers: [
        AuditEffects,
        ApiErrorMessageService,
        provideMockActions(() => actions$ as Observable<unknown>),
        { provide: AuditApiService, useValue: api },
        {
          provide: ShopContextService,
          useValue: {
            isCurrent: () => isCurrent,
            epoch: () => currentEpoch,
          },
        },
      ],
    });

    const effects = TestBed.inject(AuditEffects);
    return {
      effects,
      actions$,
      api,
      setScopeActive: (active: boolean, epoch = currentEpoch) => {
        isCurrent = active;
        currentEpoch = epoch;
      },
    };
  }

  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
  });

  it('dispatches loadEventsSucceeded on API response', async () => {
    const { effects, actions$ } = createSut();
    const resultPromise = firstValueFrom(effects.loadEvents);

    actions$.next(
      AuditActions.loadEvents({
        requestId: 'req-1',
        scope,
        filters: EMPTY_AUDIT_FILTERS,
        append: false,
      }),
    );

    const emitted = await resultPromise;
    expect(emitted).toEqual(
      AuditActions.loadEventsSucceeded({
        requestId: 'req-1',
        response: { items: [], nextCursor: null, searchWindowDays: 7 },
        append: false,
      }),
    );
  });

  it('detects Audit.WindowExceeded and resolves localized error key', async () => {
    const { effects, actions$, api } = createSut();
    api.listEvents.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: { code: 'Audit.WindowExceeded', title: 'Audit.WindowExceeded' },
          }),
      ),
    );
    const resultPromise = firstValueFrom(effects.loadEvents);

    actions$.next(
      AuditActions.loadEvents({
        requestId: 'req-2',
        scope,
        filters: { ...EMPTY_AUDIT_FILTERS, fromDate: '2026-10-01' },
        append: false,
      }),
    );

    const emitted = await resultPromise;
    expect(emitted).toEqual(
      AuditActions.loadEventsFailed({
        requestId: 'req-2',
        errorKey: 'apiErrors.auditWindowExceeded',
        windowExceeded: true,
        append: false,
      }),
    );
  });

  it('drops responses when the shop scope changed while the request was in flight', () => {
    const { effects, actions$, api, setScopeActive } = createSut();
    const pending$ = new Subject<{ items: []; nextCursor: null; searchWindowDays: number }>();
    api.listEvents.mockReturnValueOnce(pending$.asObservable());

    const emitted: unknown[] = [];
    const subscription = effects.loadEvents.subscribe((action) => emitted.push(action));

    actions$.next(
      AuditActions.loadEvents({
        requestId: 'req-3',
        scope,
        filters: EMPTY_AUDIT_FILTERS,
        append: false,
      }),
    );

    setScopeActive(false, 2);
    pending$.next({ items: [], nextCursor: null, searchWindowDays: 7 });
    pending$.complete();

    expect(emitted).toEqual([]);
    subscription.unsubscribe();
  });

  it('loads actors and handles actor lookup errors without failing the page', async () => {
    const { effects, actions$, api } = createSut();
    const okPromise = firstValueFrom(effects.loadActors);
    actions$.next(AuditActions.loadActors({ requestId: 'a-1', scope }));
    expect(await okPromise).toEqual(
      AuditActions.loadActorsSucceeded({
        requestId: 'a-1',
        actors: [{ userId: 'user-1', displayName: 'Owner', role: 'Owner' }],
      }),
    );

    api.listActors.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    const failPromise = firstValueFrom(effects.loadActors);
    actions$.next(AuditActions.loadActors({ requestId: 'a-2', scope }));
    expect(await failPromise).toEqual(AuditActions.loadActorsFailed({ requestId: 'a-2' }));
  });
});
