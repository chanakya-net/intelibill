import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type { SupplierBillPage } from '@intelibill/api';
import { switchMap } from 'rxjs';

import { API_BASE_URL, SUPPLIER_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';

interface SupplierOption {
  readonly supplierId: string;
  readonly name: string;
  readonly gstin: string | null;
  readonly isActive: boolean;
}

@Injectable({ providedIn: 'root' })
export class Gstr2bBills {
  private readonly http = inject(HttpClient);

  suppliers(scope: ScopeOwner) {
    return this.http.get<readonly SupplierOption[]>(SUPPLIER_ENDPOINTS.list, {
      params: { include_system: false },
      context: scopedRequestContext(scope),
    });
  }

  candidates(scope: ScopeOwner, gstin: string | null, cursor: string | null) {
    return this.suppliers(scope).pipe(switchMap((suppliers) => {
      const supplier = suppliers.find((item) => item.gstin === gstin && !!gstin);
      return this.http.get<SupplierBillPage>(`${API_BASE_URL}/supplier-bills`, {
        params: {
          status: 'Recorded',
          pageSize: 25,
          ...(supplier ? { supplierId: supplier.supplierId } : {}),
          ...(cursor ? { cursor } : {}),
        },
        context: scopedRequestContext(scope),
      });
    }));
  }
}
