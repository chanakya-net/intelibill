import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { defer, finalize, forkJoin, type Observable } from 'rxjs';

import { BANK_ACCOUNT_ENDPOINTS, EXPENSE_ENDPOINTS, SHOP_ENDPOINTS } from '../../../core/auth/auth.constants';
import { ScopeMismatchError, scopedRequestContext } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import type {
  TallyBank, TallyExpenseCategory, TallyMappingUpdate, TallyProfile, TallyProfileUpdate,
} from '../models/tally.models';

@Injectable({ providedIn: 'root' })
export class TallyProfileService {
  private readonly http = inject(HttpClient);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly shop = inject(ShopContextService);

  get(owner: ScopeOwner): Observable<TallyProfile> {
    return this.http.get<TallyProfile>(SHOP_ENDPOINTS.tallyProfile(owner.shopId), { context: scopedRequestContext(owner) });
  }

  save(owner: ScopeOwner, request: TallyProfileUpdate): Observable<TallyProfile> {
    return this.write(owner, SHOP_ENDPOINTS.tallyProfile(owner.shopId), request);
  }

  saveMappings(owner: ScopeOwner, request: TallyMappingUpdate): Observable<TallyProfile> {
    return this.write(owner, SHOP_ENDPOINTS.tallyLedgerMappings(owner.shopId), request);
  }

  mappingSources(owner: ScopeOwner) {
    return forkJoin({
      banks: this.http.get<readonly TallyBank[]>(BANK_ACCOUNT_ENDPOINTS.list, { context: scopedRequestContext(owner) }),
      categories: this.http.get<readonly TallyExpenseCategory[]>(EXPENSE_ENDPOINTS.categories, { context: scopedRequestContext(owner) }),
    });
  }

  private write(owner: ScopeOwner, url: string, request: TallyProfileUpdate | TallyMappingUpdate): Observable<TallyProfile> {
    return defer(() => {
      if (!this.permissions.isOwnerOfActiveShop()) throw new ScopeMismatchError();
      const lease = this.shop.beginMutation();
      return this.http.put<TallyProfile>(url, request, { context: scopedRequestContext(owner) })
        .pipe(finalize(() => lease.release()));
    });
  }
}
