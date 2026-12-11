import { type EntityState, createEntityAdapter } from '@ngrx/entity';
import { createFeature, createReducer, on } from '@ngrx/store';

import { EMPTY_GST_GAP_COUNTS, type GstGapCounts } from '../../../shared/gst/gst-supply-class';
import type {
  InventoryCatalogQuery,
  InventoryCatalogSummary,
  Item,
} from '../services/inventory.models';
import { type ItemMutationType, InventoryActions } from './inventory.actions';

export const inventoryFeatureKey = 'inventory';

export const inventoryAdapter = createEntityAdapter<Item>({
  selectId: (item) => item.id,
});

export interface InventoryState extends EntityState<Item> {
  readonly loadingItems: boolean;
  readonly submitting: boolean;
  readonly errorMessage: string;
  readonly loadErrorMessage: string;
  readonly lastMutationType: ItemMutationType | null;
  readonly lastMutationSucceeded: boolean;
  readonly lastAddedItem: Item | null;
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
  readonly summary: InventoryCatalogSummary | null;
  readonly gstGaps: GstGapCounts;
  readonly latestQuery: InventoryCatalogQuery;
}

const initialState: InventoryState = inventoryAdapter.getInitialState({
  loadingItems: false,
  submitting: false,
  errorMessage: '',
  loadErrorMessage: '',
  lastMutationType: null,
  lastMutationSucceeded: false,
  lastAddedItem: null,
  totalCount: 0,
  pageNumber: 1,
  pageSize: 20,
  summary: null,
  gstGaps: EMPTY_GST_GAP_COUNTS,
  latestQuery: {
    search: '',
    status: 'all',
    pageNumber: 1,
    pageSize: 20,
  },
});

export const inventoryReducer = createReducer(
  initialState,
  on(InventoryActions.loadItemsRequested, (state, { query }) => ({
    ...state,
    loadingItems: true,
    errorMessage: '',
    loadErrorMessage: '',
    latestQuery: query ?? state.latestQuery,
  })),
  on(
    InventoryActions.loadItemsSucceeded,
    (state, { items, totalCount, pageNumber, pageSize, summary, gstGaps }) =>
      inventoryAdapter.setAll([...items], {
        ...state,
        loadingItems: false,
        errorMessage: '',
        loadErrorMessage: '',
        totalCount,
        pageNumber,
        pageSize,
        summary,
        gstGaps: gstGaps ?? EMPTY_GST_GAP_COUNTS,
      }),
  ),
  on(InventoryActions.loadItemsFailed, (state, { errorMessage }) => ({
    ...state,
    loadingItems: false,
    errorMessage,
    loadErrorMessage: errorMessage,
  })),

  on(InventoryActions.addItemRequested, (state) => ({
    ...state,
    submitting: true,
    errorMessage: '',
    lastMutationType: 'add-item',
    lastMutationSucceeded: false,
  })),
  on(InventoryActions.addItemSucceeded, (state, { item }) => ({
    ...state,
    submitting: false,
    errorMessage: '',
    lastMutationType: 'add-item',
    lastMutationSucceeded: true,
    lastAddedItem: item,
  })),
  on(InventoryActions.addItemFailed, (state, { errorMessage }) => ({
    ...state,
    submitting: false,
    errorMessage,
    lastMutationType: 'add-item',
    lastMutationSucceeded: false,
  })),

  on(InventoryActions.updateItemRequested, (state) => ({
    ...state,
    submitting: true,
    errorMessage: '',
    lastMutationType: 'update-item',
    lastMutationSucceeded: false,
  })),
  on(InventoryActions.updateItemSucceeded, (state) => ({
    ...state,
    submitting: false,
    errorMessage: '',
    lastMutationType: 'update-item',
    lastMutationSucceeded: true,
  })),
  on(InventoryActions.updateItemFailed, (state, { errorMessage }) => ({
    ...state,
    submitting: false,
    errorMessage,
    lastMutationType: 'update-item',
    lastMutationSucceeded: false,
  })),

  on(InventoryActions.clearError, (state) => ({
    ...state,
    errorMessage: '',
  })),
  on(InventoryActions.clearMutationStatus, (state) => ({
    ...state,
    lastMutationType: null,
    lastMutationSucceeded: false,
    lastAddedItem: null,
  })),
);

export const inventoryFeature = createFeature({
  name: inventoryFeatureKey,
  reducer: inventoryReducer,
});
