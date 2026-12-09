import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { throwError } from 'rxjs';

import type { GstLookupReply } from '../../shared/gst/gst-registration-lookup.models';
import { API_BASE_URL } from '../auth/auth.constants';
import { ScopeMismatchError, scopedRequestContext } from '../context/scoped-request';
import { ShopContextService } from '../context/shop-context.service';

@Injectable({ providedIn: 'root' })
export class PartyGstLookupService {
  private readonly http = inject(HttpClient);
  private readonly context = inject(ShopContextService);

  lookupRegistration(gstin: string, partyType: 'customer' | 'supplier') {
    const scope = this.context.scope();
    if (!scope?.shopId) {
      return throwError(() => new ScopeMismatchError());
    }
    return this.http.post<GstLookupReply>(
      `${API_BASE_URL}/parties/gst-lookup`,
      { gstin, partyType },
      { context: scopedRequestContext(scope) },
    );
  }
}
