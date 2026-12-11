import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Actions, ofType } from '@ngrx/effects';
import { catchError, firstValueFrom, of } from 'rxjs';

import { SHOP_ENDPOINTS } from '../../core/auth/auth.constants';
import { AuthService } from '../../core/auth/auth.service';
import { scopedRequestContext } from '../../core/context/scoped-request';
import { ShopContextService } from '../../core/context/shop-context.service';
import { ShopUpdatesSignalRService } from '../../core/services/shop-updates-signalr.service';
import type { GstFilingProfileDto } from '../../features/shops/services/shop-gst-filing-profile.models';
import type { ShopDetails } from '../../features/shops/services/shop.service';
import { ShopsActions } from '../../features/shops/state/shops.actions';
import { minimumHsnDigits } from './gst-supply-class';

export type GstReturnsCapability =
  | { readonly status: 'loading' }
  | { readonly status: 'ready'; readonly allowed: boolean }
  | { readonly status: 'error' };

@Injectable({ providedIn: 'root' })
export class ShopGstCatalogueContextService {
  private readonly http = inject(HttpClient, { optional: true });
  private readonly auth = inject(AuthService, { optional: true });
  private readonly shopContext = inject(ShopContextService, { optional: true });
  private readonly actions = inject(Actions, { optional: true });
  private readonly updates = inject(ShopUpdatesSignalRService, { optional: true });

  readonly isRegularShop = signal(false);
  readonly minHsnDigits = signal(4);
  private readonly refreshing = signal(false);
  private readonly details = signal<ShopDetails | null | undefined>(undefined);
  private readonly readScope = signal<{ userId: string; shopId: string; epoch: number } | null>(null);
  private readonly scopedDetails = computed(() => {
    const scope = this.shopContext?.scope();
    const readScope = this.readScope();
    if (!scope || !readScope || this.shopContext?.dataRestricted()
      || this.auth?.session()?.activeShopId !== scope.shopId
      || scope.userId !== readScope.userId || scope.shopId !== readScope.shopId || scope.epoch !== readScope.epoch) {
      return undefined;
    }
    return this.details();
  });
  readonly capability = computed<GstReturnsCapability>(() => {
    const details = this.scopedDetails();
    if (details === undefined || this.refreshing()) {
      return { status: 'loading' };
    }
    return typeof details?.canUseGstReturns === 'boolean'
      ? { status: 'ready', allowed: details.canUseGstReturns }
      : { status: 'error' };
  });
  readonly salesGstMode = computed(() => this.refreshing() ? undefined : this.scopedDetails()?.salesGstMode);
  readonly noGst = computed(() => this.scopedDetails()?.salesGstMode === 'NoGst');

  // The resolved details are also an identity for an asynchronous suggestion. A shop switch or
  // a same-shop refresh invalidates it before another profile can be used.
  readonly salesHsnLookupContext = computed(() => {
    if (this.noGst()) return null;
    return this.refreshing() ? undefined : this.scopedDetails();
  });

  private loadedScopeKey = '';
  private generation = 0;

  constructor() {
    this.actions?.pipe(ofType(ShopsActions.updateShopTaxProfileSucceeded), takeUntilDestroyed())
      .subscribe(({ details }) => {
        const scope = this.shopContext?.scope();
        if (scope && details.shopId === scope.shopId && details.shopId === this.auth?.session()?.activeShopId) {
          this.details.set(details);
          this.refresh();
        }
      });
    this.updates?.reconnected$.pipe(takeUntilDestroyed()).subscribe(() => this.refresh());
    effect(() => {
      const shopId = this.auth?.session()?.activeShopId ?? null;
      const scope = this.shopContext?.scope() ?? null;
      const restricted = this.shopContext?.dataRestricted() ?? false;
      if (!this.http || !shopId || !scope || scope.shopId !== shopId || restricted) {
        this.loadedScopeKey = '';
        this.readScope.set(null);
        this.generation++;
        this.details.set(undefined);
        this.refreshing.set(false);
        this.isRegularShop.set(false);
        this.minHsnDigits.set(4);
        return;
      }
      const key = `${scope.userId}:${shopId}:${scope.epoch}`;
      if (key !== this.loadedScopeKey) {
        this.loadedScopeKey = key;
        this.details.set(undefined);
        this.readScope.set(scope);
        this.isRegularShop.set(false);
        this.minHsnDigits.set(4);
        this.startRead(shopId, { userId: scope.userId, shopId }, key);
      }
    });
  }

  refresh(): void {
    const scope = this.shopContext?.scope();
    if (!scope || this.loadedScopeKey !== `${scope.userId}:${scope.shopId}:${scope.epoch}`
      || this.auth?.session()?.activeShopId !== scope.shopId || this.shopContext?.dataRestricted()) {
      return;
    }
    this.startRead(scope.shopId, { userId: scope.userId, shopId: scope.shopId }, this.loadedScopeKey);
  }

  private startRead(shopId: string, owner: { userId: string; shopId: string }, key: string): void {
    if (!this.http) {
      return;
    }
    const generation = ++this.generation;
    this.refreshing.set(true);
    const options = { context: scopedRequestContext(owner) };
    const shop = firstValueFrom(this.http.get<ShopDetails>(SHOP_ENDPOINTS.details(shopId), options)
      .pipe(catchError(() => of(null))));
    const filing = firstValueFrom(this.http.get<GstFilingProfileDto>(SHOP_ENDPOINTS.gstFilingProfile(shopId), options)
      .pipe(catchError(() => of(null))));
    void shop.then((details) => {
      if (!this.isCurrent(key, generation)) {
        return;
      }
      this.details.set(details?.shopId === shopId ? details : null);
      this.refreshing.set(false);
    });
    void Promise.all([shop, filing]).then(([details, profile]) => {
      if (!this.isCurrent(key, generation)) {
        return;
      }
      const tax = details?.taxProfile;
      this.isRegularShop.set(tax?.taxRegime === 'Regular');
      this.minHsnDigits.set(tax?.taxRegime === 'Regular'
        ? minimumHsnDigits(profile?.inForceToday?.turnoverBand, tax.eInvoiceStatus) : 4);
    });
  }

  private isCurrent(key: string, generation: number): boolean {
    const scope = this.shopContext?.scope();
    return !!scope && !this.shopContext?.dataRestricted() && this.auth?.session()?.activeShopId === scope.shopId
      && `${scope.userId}:${scope.shopId}:${scope.epoch}` === key
      && this.loadedScopeKey === key && this.generation === generation;
  }
}
