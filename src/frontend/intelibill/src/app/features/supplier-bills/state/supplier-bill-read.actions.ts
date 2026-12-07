import type { ShopScope } from '../../../core/context/shop-scope';
import type {
  SupplierBillDetail,
  SupplierBillPage,
  SupplierBillPreviewRequest,
  SupplierBillQuery,
  UnbilledReceiptLotPage,
  UnbilledReceiptLotQuery,
} from '@intelibill/api';
import { createActionGroup, props } from '@ngrx/store';

import type { BillSupplierOption } from '../services/supplier-bill.service';

export interface BillReadQueries {
  readonly list: SupplierBillQuery;
  readonly invoices: SupplierBillQuery;
  readonly detail: string;
  readonly lots: UnbilledReceiptLotQuery | null;
  readonly seedLots: UnbilledReceiptLotQuery | null;
  readonly preview: SupplierBillPreviewRequest | null;
  readonly suppliers: null;
}

export interface BillReadValues {
  readonly list: SupplierBillPage;
  readonly invoices: SupplierBillPage;
  readonly detail: SupplierBillDetail;
  readonly lots: UnbilledReceiptLotPage;
  readonly seedLots: UnbilledReceiptLotPage;
  readonly preview: SupplierBillDetail | null;
  readonly suppliers: readonly BillSupplierOption[];
}

export type BillReadKind = keyof BillReadQueries;
export type BillReadQuery = {
  [Kind in BillReadKind]: { readonly kind: Kind; readonly query: BillReadQueries[Kind] };
}[BillReadKind];

interface BillReadIdentity {
  readonly requestId: string;
  readonly scope: ShopScope;
}

export const SupplierBillRead = createActionGroup({
  source: 'Supplier Bills',
  events: {
    'Load': props<BillReadIdentity & BillReadQuery>(),
    'Loaded': props<{
      readonly requestId: string;
      readonly kind: BillReadKind;
      readonly value: BillReadValues[BillReadKind];
    }>(),
    'Failed': props<{ readonly requestId: string; readonly kind: BillReadKind; readonly errorKey: string }>(),
  },
});
