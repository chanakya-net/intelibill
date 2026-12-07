import { createActionGroup, createFeature, createReducer, on, props } from '@ngrx/store';

import { ShopContextActions } from '../../../core/context/shop-context.actions';
import type { ShopScope } from '../../../core/context/shop-scope';
import type { CaseDetail, Match, MatchCase, Page, Query, StatementImport, Summary } from './gstr2b.models';

export interface ReadValues {
  readonly summary: Summary;
  readonly imports: readonly StatementImport[];
  readonly matches: Page<Match>;
  readonly cases: Page<MatchCase>;
  readonly detail: CaseDetail;
}

export type ReadKind = keyof ReadValues;
export type ReadRequest = { readonly kind: ReadKind; readonly id: string; readonly period: string; readonly scope: ShopScope }
  & ({ readonly kind: 'summary' | 'imports' } | { readonly kind: 'matches' | 'cases'; readonly query: Query }
    | { readonly kind: 'detail'; readonly caseId: string });
export type ReadResult = { [K in ReadKind]: { readonly kind: K; readonly value: ReadValues[K] } }[ReadKind];
type ReadSlot<T> = { readonly id: string; readonly busy: boolean; readonly error: string; readonly value: T | null };
type Gstr2bState = { [K in ReadKind]: ReadSlot<ReadValues[K]> } & {
  readonly period: string;
  readonly matchesQuery: Query;
  readonly casesQuery: Query;
  readonly caseId: string;
  readonly writeBusy: boolean;
  readonly writeError: string;
};

export const gstr2bActions = createActionGroup({
  source: 'GSTR-2B',
  events: {
    'Select Period': props<{ period: string }>(),
    'Select Case': props<{ caseId: string }>(),
    'Read': props<{ request: ReadRequest }>(),
    'Read Success': props<{ id: string; result: ReadResult }>(),
    'Read Failure': props<{ kind: ReadKind; id: string; error: string }>(),
    'Write Started': props<{ period: string }>(),
    'Write Finished': props<{ period: string; error: string }>(),
  },
});

const emptySlot = { id: '', busy: false, error: '', value: null };
export const firstPage: Query = { page: 1, pageSize: 25 };
const initial: Gstr2bState = {
  period: '',
  caseId: '',
  summary: emptySlot,
  imports: emptySlot,
  matches: emptySlot,
  cases: emptySlot,
  detail: emptySlot,
  matchesQuery: firstPage,
  casesQuery: firstPage,
  writeBusy: false,
  writeError: '',
};

export const gstr2bFeature = createFeature({
  name: 'gstr2b',
  reducer: createReducer(
    initial,
    on(ShopContextActions.scopeChanged, () => initial),
    on(gstr2bActions.selectPeriod, (state, { period }) => state.period === period ? state : { ...initial, period }),
    on(gstr2bActions.selectCase, (state, { caseId }) => ({ ...state, caseId, detail: emptySlot })),
    on(gstr2bActions.read, (state, { request }) => startRead(state, request)),
    on(gstr2bActions.readSuccess, (state, { id, result }) => state[result.kind].id !== id ? state : {
      ...state,
      [result.kind]: { id, busy: false, error: '', value: result.value },
    }),
    on(gstr2bActions.readFailure, (state, { kind, id, error }) => state[kind].id !== id ? state : {
      ...state,
      [kind]: { ...state[kind], busy: false, error },
    }),
    on(gstr2bActions.writeStarted, (state, { period }) => state.period !== period ? state : {
      ...state,
      writeBusy: true,
      writeError: '',
    }),
    on(gstr2bActions.writeFinished, (state, { period, error }) => state.period !== period ? state : {
      ...state,
      writeBusy: false,
      writeError: error,
    }),
  ),
});

function startRead(state: Gstr2bState, request: ReadRequest): Gstr2bState {
  if (state.period !== request.period) return state;
  const { kind, id } = request;
  if (kind === 'detail' && request.caseId !== state.caseId) return state;
  const slot = { ...state[kind], id, busy: true, error: '' };
  if (kind === 'matches') return { ...state, matchesQuery: request.query, matches: { ...emptySlot, id, busy: true } };
  if (kind === 'cases') return { ...state, casesQuery: request.query, cases: { ...emptySlot, id, busy: true } };
  return { ...state, [kind]: slot };
}
