import { HttpClient } from '@angular/common/http';
import { Injectable, effect, inject, signal } from '@angular/core';
import { catchError, firstValueFrom, forkJoin, of } from 'rxjs';

import { SHOP_ENDPOINTS } from '../../core/auth/auth.constants';
import { AuthService } from '../../core/auth/auth.service';
import { scopedRequestContext } from '../../core/context/scoped-request';
import { ShopContextService } from '../../core/context/shop-context.service';
import type { GstFilingProfileDto } from '../../features/shops/services/shop-gst-filing-profile.models';
import type { ShopDetails } from '../../features/shops/services/shop.service';
import { minimumHsnDigits } from './gst-supply-class';

@Injectable({ providedIn: 'root' })
export class ShopGstCatalogueContextService {
  private readonly http = inject(HttpClient, { optional: true });
  private readonly auth = inject(AuthService, { optional: true });
  private readonly shopContext = inject(ShopContextService, { optional: true });

  readonly isRegularShop = signal(false);
  readonly minHsnDigits = signal(4);

  private loadedScopeKey = '';

  constructor() {
    effect(() => {
      const shopId = this.auth?.session()?.activeShopId ?? null;
      const scope = this.shopContext?.scope() ?? null;
      const restricted = this.shopContext?.dataRestricted() ?? false;
      if (!this.http || !shopId || restricted) {
        this.loadedScopeKey = '';
        this.isRegularShop.set(false);
        this.minHsnDigits.set(4);
        return;
      }

      const key = `${scope?.userId ?? ''}:${shopId}:${scope?.epoch ?? 0}`;
      if (key === this.loadedScopeKey) {
        return;
      }

      this.loadedScopeKey = key;
      void this.loadForShop(shopId, scope ? { userId: scope.userId, shopId } : null, key);
    });
  }

  private async loadForShop(
    shopId: string,
    owner: { userId: string; shopId: string } | null,
    scopeKey: string,
  ): Promise<void> {
    if (!this.http) {
      return;
    }

    const options = owner ? { context: scopedRequestContext(owner) } : undefined;
    const { shop, filingProfile } = await firstValueFrom(
      forkJoin({
        shop: this.http
          .get<ShopDetails>(SHOP_ENDPOINTS.details(shopId), options)
          .pipe(catchError(() => of(null))),
        filingProfile: this.http
          .get<GstFilingProfileDto>(SHOP_ENDPOINTS.gstFilingProfile(shopId), options)
          .pipe(catchError(() => of(null))),
      }),
    );

    if (this.loadedScopeKey !== scopeKey) {
      return;
    }

    const taxProfile = shop?.taxProfile;
    const regular = taxProfile?.taxRegime === 'Regular';
    this.isRegularShop.set(regular);
    this.minHsnDigits.set(
      regular
        ? minimumHsnDigits(filingProfile?.inForceToday?.turnoverBand, taxProfile?.eInvoiceStatus)
        : 4,
    );
  }
}
