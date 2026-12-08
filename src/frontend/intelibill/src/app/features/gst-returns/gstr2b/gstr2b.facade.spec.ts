import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideState, provideStore } from '@ngrx/store';
import { EMPTY, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { Gstr2bApi } from './gstr2b-api.service';
import { Gstr2bFacade } from './gstr2b.facade';
import { gstr2bActions, gstr2bFeature } from './gstr2b.state';
import { Store } from '@ngrx/store';

function createSut() {
  const scope = signal({ userId: 'user-1', shopId: 'shop-1', epoch: 1 });
  const exportJobs = { enqueue: vi.fn(() => of({ id: 'job-2b', state: 'Queued' })) };
  const api = {
    upload: vi.fn(),
    rematch: vi.fn(),
    caseAction: vi.fn(),
    export: vi.fn(),
  };

  TestBed.configureTestingModule({
    providers: [
      Gstr2bFacade,
      ApiErrorMessageService,
      provideStore(),
      provideState(gstr2bFeature),
      {
        provide: ShopContextService,
        useValue: {
          scope,
          dataRestricted: signal(false),
          changes$: EMPTY,
          beginMutation: () => ({ release: vi.fn() }),
        },
      },
      { provide: Gstr2bApi, useValue: api },
      { provide: ExportJobsNotificationSource, useValue: exportJobs },
    ],
  });

  const store = TestBed.inject(Store);
  store.dispatch(gstr2bActions.selectPeriod({ period: '2026-10' }));
  return { facade: TestBed.inject(Gstr2bFacade), exportJobs, api };
}

describe('Gstr2bFacade', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
  });

  it('enqueues an async Gstr2b export job instead of downloading synchronously', async () => {
    const { facade, exportJobs, api } = createSut();

    const ok = await facade.export('reconciliation');

    expect(ok).toBe(true);
    expect(api.export).not.toHaveBeenCalled();
    expect(exportJobs.enqueue).toHaveBeenCalledWith(
      {
        operationKey: expect.any(String),
        kind: 'Gstr2b',
        parameters: { period: '2026-10', kind: 'reconciliation', format: 'xlsx' },
      },
      { userId: 'user-1', shopId: 'shop-1', epoch: 1 },
    );
  });
});
