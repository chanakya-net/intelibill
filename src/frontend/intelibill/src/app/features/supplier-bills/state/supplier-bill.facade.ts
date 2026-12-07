import { Injectable, inject } from '@angular/core';
import { Store } from '@ngrx/store';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { SupplierBillRead, type BillReadQuery } from './supplier-bill-read.actions';
import { supplierBillFeature } from './supplier-bill.reducer';

@Injectable({ providedIn: 'root' })
export class SupplierBillFacade {
  private readonly store = inject(Store);
  private readonly context = inject(ShopContextService);

  readonly list = this.store.selectSignal(supplierBillFeature.selectList);
  readonly invoices = this.store.selectSignal(supplierBillFeature.selectInvoices);
  readonly detail = this.store.selectSignal(supplierBillFeature.selectDetail);
  readonly lots = this.store.selectSignal(supplierBillFeature.selectLots);
  readonly seedLots = this.store.selectSignal(supplierBillFeature.selectSeedLots);
  readonly preview = this.store.selectSignal(supplierBillFeature.selectPreview);
  readonly suppliers = this.store.selectSignal(supplierBillFeature.selectSuppliers);

  load(query: BillReadQuery): void {
    const scope = this.context.scope();
    if (scope?.shopId) {
      this.store.dispatch(SupplierBillRead.load({ ...query, requestId: crypto.randomUUID(), scope }));
    }
  }
}
