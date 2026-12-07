import { createFeature, createReducer, on } from '@ngrx/store';
import type { SupplierBillPage, UnbilledReceiptLotPage } from '@intelibill/api';
import { SupplierBillRead, type BillReadKind, type BillReadQueries, type BillReadValues } from './supplier-bill-read.actions';

export interface BillReadState<Kind extends BillReadKind> {
  readonly requestId: string;
  readonly query: BillReadQueries[Kind] | null;
  readonly value: BillReadValues[Kind] | null;
  readonly busy: boolean;
  readonly errorKey: string;
}

function emptyRead<Kind extends BillReadKind>(): BillReadState<Kind> {
  return { requestId: '', query: null, value: null, busy: false, errorKey: '' };
}

type SupplierBillState = { [Kind in BillReadKind]: BillReadState<Kind> };

export const initialSupplierBillState: SupplierBillState = {
  list: emptyRead(),
  invoices: emptyRead(),
  detail: emptyRead(),
  lots: emptyRead(),
  seedLots: emptyRead(),
  preview: emptyRead(),
  suppliers: emptyRead(),
};

export const supplierBillFeature = createFeature({
  name: 'supplierBills',
  reducer: createReducer(
    initialSupplierBillState,
    on(SupplierBillRead.load, (state, { kind, query, requestId }) => ({
      ...state,
      [kind]: {
        requestId,
        query,
        value: (kind === 'invoices' || kind === 'lots') && typeof query === 'object' && query && 'cursor' in query && query.cursor
          ? state[kind].value : null,
        busy: true,
        errorKey: '',
      },
    })),
    on(SupplierBillRead.loaded, (state, { kind, requestId, value }) =>
      state[kind].requestId === requestId
        ? { ...state, [kind]: { ...state[kind], value: mergePage(state, kind, value), busy: false } }
        : state,
    ),
    on(SupplierBillRead.failed, (state, { kind, requestId, errorKey }) =>
      state[kind].requestId === requestId
        ? { ...state, [kind]: { ...state[kind], errorKey, busy: false } }
        : state,
    ),
  ),
});

function mergePage(state: SupplierBillState, kind: BillReadKind, value: BillReadValues[BillReadKind]) {
  if (kind === 'invoices' && state.invoices.query?.cursor && state.invoices.value && isPage(value)) {
    const next = value as SupplierBillPage;
    return {
      ...next,
      items: appendItems(state.invoices.value.items, next.items, (item) => item.id),
    };
  }
  if (kind === 'lots' && state.lots.query?.cursor && state.lots.value && isPage(value)) {
    const next = value as UnbilledReceiptLotPage;
    return {
      ...next,
      items: appendItems(state.lots.value.items, next.items, (item) => item.receiptValueId),
    };
  }
  return value;
}

function appendItems<T>(previous: readonly T[], next: readonly T[], identity: (item: T) => string): readonly T[] {
  const seen = new Set(previous.map(identity));
  return [...previous, ...next.filter((item) => !seen.has(identity(item)))];
}

function isPage(value: BillReadValues[BillReadKind]): value is SupplierBillPage | UnbilledReceiptLotPage {
  return !!value && 'items' in value && 'nextCursor' in value;
}
