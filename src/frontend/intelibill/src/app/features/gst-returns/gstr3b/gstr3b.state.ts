import { createActionGroup, createFeature, createReducer, emptyProps, on, props } from '@ngrx/store';

import { ShopContextActions } from '../../../core/context/shop-context.actions';
import { fiscalYearOfPeriod } from '../../../shared/utils/period-labels';
import type { GstReturnPeriodSummaryDto } from '../services/gst-returns.models';
import type { Gstr3bExportFormat, Gstr3bView, Gstr3bWorksheet } from './gstr3b.models';

export const gstr3bActions = createActionGroup({
  source: 'GSTR-3B',
  events: {
    Load: props<{ period: string; requestId: string }>(),
    'Load Succeeded': props<{ requestId: string; worksheet: Gstr3bWorksheet }>(),
    'Load Failed': props<{ requestId: string; error: string }>(),
    'Select View': props<{ view: Gstr3bView }>(),
    'Operation Started': props<{ operationId: string; format: Gstr3bExportFormat | null }>(),
    'Operation Finished': props<{ operationId: string; error: string }>(),
    'Clear Operation Error': emptyProps(),
    Reset: emptyProps(),
  },
});

interface Gstr3bState {
  readonly period: string;
  readonly requestId: string;
  readonly worksheet: Gstr3bWorksheet | null;
  readonly view: Gstr3bView;
  readonly loading: boolean;
  readonly loadError: string;
  readonly operationId: string;
  readonly downloading: Gstr3bExportFormat | null;
  readonly operationError: string;
}

const initial: Gstr3bState = {
  period: '',
  requestId: '',
  worksheet: null,
  view: 'current',
  loading: false,
  loadError: '',
  operationId: '',
  downloading: null,
  operationError: '',
};

export const gstr3bFeature = createFeature({
  name: 'gstr3b',
  reducer: createReducer(
    initial,
    on(ShopContextActions.scopeChanged, gstr3bActions.reset, () => initial),
    on(gstr3bActions.load, (state, { period, requestId }) => ({
      ...(period === state.period ? state : initial),
      period,
      requestId,
      loading: true,
      loadError: '',
    })),
    on(gstr3bActions.loadSucceeded, (state, { requestId, worksheet }) => {
      if (state.requestId !== requestId) return state;
      const view = nextView(state, worksheet);
      return { ...state, worksheet, view, loading: false };
    }),
    on(gstr3bActions.loadFailed, (state, { requestId, error }) => state.requestId === requestId
      ? { ...state, loading: false, loadError: error }
      : state),
    on(gstr3bActions.selectView, (state, { view }) => view === 'current' || state.worksheet?.[view]
      ? { ...state, view }
      : state),
    on(gstr3bActions.operationStarted, (state, { operationId, format }) => ({
      ...state, operationId, downloading: format, operationError: '',
    })),
    on(gstr3bActions.operationFinished, (state, { operationId, error }) => state.operationId === operationId
      ? { ...state, operationId: '', downloading: null, operationError: error }
      : state),
    on(gstr3bActions.clearOperationError, (state) => ({ ...state, operationError: '' })),
  ),
});

export function toGstr3bPeriod(period: Pick<GstReturnPeriodSummaryDto, 'period' | 'periodKind'>): string {
  if (period.periodKind === 'Month') return period.period;
  const quarter = Math.ceil(Number(period.period.slice(5, 7)) / 3);
  return `${period.period.slice(0, 4)}-Q${quarter}`;
}

function nextView(state: Gstr3bState, worksheet: Gstr3bWorksheet): Gstr3bView {
  if (worksheet.filed && !state.worksheet?.filed) return 'filed';
  if (state.view !== 'current' && worksheet[state.view]) return state.view;
  return 'current';
}

export function fiscalYearOfGstr3bPeriod(period: string): number | null {
  const quarter = /^(\d{4})-Q([1-4])$/.exec(period);
  if (!quarter) return fiscalYearOfPeriod(period);
  const firstMonth = String((Number(quarter[2]) - 1) * 3 + 1).padStart(2, '0');
  return fiscalYearOfPeriod(`${quarter[1]}-${firstMonth}`);
}
