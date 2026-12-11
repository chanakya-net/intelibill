import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { type Observable, defer } from 'rxjs';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ShopScope } from '../../../core/context/shop-scope';
import { FinancialOperationIntentService } from '../../../core/services/financial-operation-intent.service';

export interface ShopPurchaseBasis {
  readonly supplierPayableBasis: 'ReceiptLots' | 'SupplierBills';
  readonly supplierPayableBasisSince: string | null;
  readonly inventoryCostBasis: 'TaxInclusiveAsRecorded' | 'ExcludeRecoverableGst';
  readonly inventoryCostBasisSince: string | null;
}

export type PurchaseBasisSwitch = 'supplier-payable-basis-switch' | 'inventory-cost-basis-switch';

@Injectable({ providedIn: 'root' })
export class ShopPurchaseBasisService {
  private readonly http = inject(HttpClient);
  private readonly intents = inject(FinancialOperationIntentService);
  private readonly url = API_BASE_URL + '/shops/current';

  load(scope: ShopScope): Observable<ShopPurchaseBasis> {
    return this.http.get<ShopPurchaseBasis>(this.url + '/purchase-basis', { context: scopedRequestContext(scope) });
  }

  switch(scope: ShopScope, type: PurchaseBasisSwitch, effectiveFrom: string): Observable<ShopPurchaseBasis> {
    return defer(() => {
      const prior = this.intents.pending<{ effectiveFrom?: string }>(scope, type, scope.shopId);
      const payload = type === 'inventory-cost-basis-switch' ? { effectiveFrom } : {};
      const intent = prior ?? this.intents.prepare(scope, type, scope.shopId, payload);
      const endpoint = type === 'inventory-cost-basis-switch' ? '/inventory-cost-basis' : '/supplier-payable-basis';
      return this.intents.send(scope, intent, (body, operationKey) => this.http.put<ShopPurchaseBasis>(
        this.url + endpoint, { ...body, operationKey }, { context: scopedRequestContext(scope) },
      ), prior !== null);
    });
  }
}
