import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Store, provideState, provideStore } from '@ngrx/store';
import { EMPTY, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { Gstr3bApi } from './gstr3b-api.service';
import { Gstr3bFacade } from './gstr3b.facade';
import type { Gstr3bFigures, Gstr3bWorksheet } from './gstr3b.models';
import { gstr3bActions, gstr3bFeature } from './gstr3b.state';

const EMPTY_FIGURES: Gstr3bFigures = {
  figuresHash: 'hash-1',
  rows: [],
  posRows: [],
  adjustments: [],
  checklist: [],
  gstr1Source: 'Live',
  statements: [],
  onlyInBooks: null,
  openCases: null,
  unregisteredRcm: null,
  reclaimSuggestions: [],
};

const WORKSHEET: Gstr3bWorksheet = {
  gstin: '29ABCDE1234F1Z5',
  period: '2026-10',
  periodStart: '2026-10-01',
  periodEnd: '2026-10-31',
  status: 'Filed',
  current: EMPTY_FIGURES,
  prepared: EMPTY_FIGURES,
  filed: EMPTY_FIGURES,
  changedSinceFiling: false,
  canPrepare: false,
  canFile: false,
};

function createSut() {
  const scope = signal({ userId: 'user-1', shopId: 'shop-1', epoch: 1 });
  const exportJobs = { enqueue: vi.fn(() => of({ id: 'job-3b', state: 'Queued' })) };
  const api = {
    worksheet: vi.fn(),
    export: vi.fn(),
    record: vi.fn(),
    reverse: vi.fn(),
  };

  TestBed.configureTestingModule({
    providers: [
      Gstr3bFacade,
      ApiErrorMessageService,
      provideStore(),
      provideState(gstr3bFeature),
      {
        provide: ShopContextService,
        useValue: {
          scope,
          dataRestricted: signal(false),
          changes$: EMPTY,
          beginMutation: () => ({ release: vi.fn() }),
        },
      },
      { provide: Gstr3bApi, useValue: api },
      { provide: ExportJobsNotificationSource, useValue: exportJobs },
    ],
  });

  const store = TestBed.inject(Store);
  store.dispatch(gstr3bActions.load({ period: '2026-10', requestId: 'req-1' }));
  store.dispatch(gstr3bActions.loadSucceeded({ requestId: 'req-1', worksheet: WORKSHEET }));
  return { facade: TestBed.inject(Gstr3bFacade), exportJobs, api };
}

describe('Gstr3bFacade', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
  });

  it('enqueues an async Gstr3b export job with active view and format', async () => {
    const { facade, exportJobs, api } = createSut();
    facade.selectView('filed');

    const ok = await facade.download('pdf');

    expect(ok).toBe(true);
    expect(api.export).not.toHaveBeenCalled();
    expect(exportJobs.enqueue).toHaveBeenCalledWith(
      {
        operationKey: expect.any(String),
        kind: 'Gstr3b',
        parameters: { period: '2026-10', format: 'pdf', view: 'filed' },
      },
      { userId: 'user-1', shopId: 'shop-1', epoch: 1 },
    );
  });

  it('refuses export when view is prepared', async () => {
    const { facade, exportJobs } = createSut();
    facade.selectView('prepared');

    const ok = await facade.download('xlsx');

    expect(ok).toBe(false);
    expect(exportJobs.enqueue).not.toHaveBeenCalled();
  });
});
