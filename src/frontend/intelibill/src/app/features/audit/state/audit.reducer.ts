import type { AuditEventDto } from '@intelibill/api';
import { createFeature, createReducer, on } from '@ngrx/store';

import { AuditActions } from './audit.actions';
import {
  DEFAULT_AUDIT_SEARCH_WINDOW_DAYS,
  EMPTY_AUDIT_FILTERS,
  mergeAndSortAuditEvents,
  type AuditActorOption,
  type AuditFilters,
} from './audit.models';

export interface AuditState {
  readonly filters: AuditFilters;
  readonly items: readonly AuditEventDto[];
  readonly nextCursor: string | null;
  readonly searchWindowDays: number;
  readonly loading: boolean;
  readonly loadingMore: boolean;
  readonly activeRequestId: string;
  readonly errorKey: string;
  readonly windowExceeded: boolean;
  readonly actors: readonly AuditActorOption[];
  readonly actorsRequestId: string;
  readonly selectedEventId: string | null;
}

export const initialAuditState: AuditState = {
  filters: EMPTY_AUDIT_FILTERS,
  items: [],
  nextCursor: null,
  searchWindowDays: DEFAULT_AUDIT_SEARCH_WINDOW_DAYS,
  loading: false,
  loadingMore: false,
  activeRequestId: '',
  errorKey: '',
  windowExceeded: false,
  actors: [],
  actorsRequestId: '',
  selectedEventId: null,
};

export const auditFeature = createFeature({
  name: 'audit',
  reducer: createReducer(
    initialAuditState,
    on(AuditActions.loadEvents, (state, { requestId, filters, append }) => ({
      ...state,
      filters: append ? state.filters : filters,
      items: append ? state.items : [],
      nextCursor: append ? state.nextCursor : null,
      loading: !append,
      loadingMore: append,
      activeRequestId: requestId,
      errorKey: '',
      windowExceeded: false,
      selectedEventId: append ? state.selectedEventId : null,
    })),
    on(AuditActions.loadEventsSucceeded, (state, { requestId, response, append }) => {
      if (state.activeRequestId !== requestId) {
        return state;
      }
      return {
        ...state,
        items: append
          ? mergeAndSortAuditEvents(state.items, response.items)
          : mergeAndSortAuditEvents([], response.items),
        nextCursor: response.nextCursor,
        searchWindowDays:
          response.searchWindowDays > 0 ? response.searchWindowDays : state.searchWindowDays,
        loading: false,
        loadingMore: false,
        errorKey: '',
        windowExceeded: false,
      };
    }),
    on(AuditActions.loadEventsFailed, (state, { requestId, errorKey, windowExceeded }) => {
      if (state.activeRequestId !== requestId) {
        return state;
      }
      return {
        ...state,
        loading: false,
        loadingMore: false,
        errorKey,
        windowExceeded,
      };
    }),
    on(AuditActions.loadActors, (state, { requestId }) => ({
      ...state,
      actorsRequestId: requestId,
    })),
    on(AuditActions.loadActorsSucceeded, (state, { requestId, actors }) =>
      state.actorsRequestId === requestId ? { ...state, actors } : state,
    ),
    on(AuditActions.selectEvent, (state, { eventId }) => ({
      ...state,
      selectedEventId: eventId,
    })),
    on(AuditActions.clearError, (state) => ({
      ...state,
      errorKey: '',
      windowExceeded: false,
    })),
  ),
});
