import { DOCUMENT } from '@angular/common';
import { type HttpErrorResponse, HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { Actions, ofType } from '@ngrx/effects';
import { catchError, filter, firstValueFrom, fromEvent, map, merge, of, retry, tap, throwError, timer } from 'rxjs';

import { SHOP_ENDPOINTS } from '../../core/auth/auth.constants';
import { AuthService } from '../../core/auth/auth.service';
import { scopedRequestContext } from '../../core/context/scoped-request';
import { ShopContextService } from '../../core/context/shop-context.service';
import type { ShopScope } from '../../core/context/shop-scope';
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
  private readonly destroyRef = inject(DestroyRef);
  private readonly http = inject(HttpClient, { optional: true });
  private readonly auth = inject(AuthService, { optional: true });
  private readonly shopContext = inject(ShopContextService, { optional: true });
  private readonly actions = inject(Actions, { optional: true });
  private readonly updates = inject(ShopUpdatesSignalRService, { optional: true });

  private readonly browser = inject(DOCUMENT).defaultView;
  private readonly online = toSignal(this.browser ? merge(
    fromEvent(this.browser, 'online').pipe(
      tap(() => void this.updates?.startConnection()),
      map(() => true),
    ),
    fromEvent(this.browser, 'offline').pipe(map(() => false)),
  ) : of(false), { initialValue: this.browser?.navigator?.onLine ?? false });

  private readonly activeScope = computed(() => {
    const scope = this.shopContext?.scope();
    return scope?.shopId && this.auth?.session()?.activeShopId === scope.shopId && !this.shopContext?.dataRestricted()
      ? scope : null;
  });
  private readonly canReadFilingProfile = computed(() => {
    const shopId = this.activeScope()?.shopId;
    const role = this.auth?.session()?.shops?.find((shop) => shop.shopId === shopId)?.role.toLowerCase();
    return role === 'owner' || role === 'manager';
  });

  readonly isRegularShop = signal(false);
  readonly minHsnDigits = signal(4);
  private readonly refreshing = signal(false);
  private readonly details = signal<ShopDetails | null | undefined>(undefined);
  private readonly readScope = signal<ShopScope | null>(null);
  private readonly scopedDetails = computed(() => {
    const scope = this.activeScope();
    return scope && scope === this.readScope() ? this.details() : undefined;
  });
  readonly capability = computed<GstReturnsCapability>(() => {
    if (!this.activeScope() || !this.online()) return { status: 'ready', allowed: false };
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

  // HSN suggestions made under an older profile must be discarded after a shop change or refresh.
  readonly salesHsnLookupContext = computed(() => {
    if (!this.activeScope() || !this.online()) return null;
    if (this.refreshing()) return undefined;
    return this.noGst() ? null : this.scopedDetails();
  });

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
    this.updates?.updates$?.pipe(
      filter((event) => event.eventType === 'ShopTaxProfileChanged' && event.shopId === this.activeScope()?.shopId),
      takeUntilDestroyed(),
    ).subscribe(() => this.refresh());
    effect(() => {
      const scope = this.activeScope();
      const online = this.online();
      const canReadFilingProfile = this.canReadFilingProfile();
      untracked(() => {
        if (this.readScope() !== scope) {
          this.details.set(undefined);
          this.readScope.set(scope);
          this.isRegularShop.set(false);
          this.minHsnDigits.set(4);
        }
        if (scope && online) {
          void this.startRead(scope, canReadFilingProfile);
        } else {
          this.generation++;
          this.refreshing.set(false);
        }
      });
    });
  }

  refresh(): void {
    const scope = this.activeScope();
    if (scope && this.readScope() === scope && this.online()) {
      void this.startRead(scope, this.canReadFilingProfile());
    }
  }

  private async startRead(scope: ShopScope, canReadFilingProfile: boolean): Promise<void> {
    if (!this.http) return;

    const generation = ++this.generation;
    this.refreshing.set(true);
    const options = { context: scopedRequestContext(scope), timeout: 5_000 };
    const details = await firstValueFrom(this.http.get<ShopDetails>(SHOP_ENDPOINTS.details(scope.shopId), options).pipe(
      retry({ count: 2, delay: (error: HttpErrorResponse, attempt) =>
        this.isCurrent(scope, generation) && (error.status === 0 || error.status >= 500)
          ? timer(attempt * 500)
          : throwError(() => error) }),
      catchError(() => of(null)),
      takeUntilDestroyed(this.destroyRef),
    ), { defaultValue: null });
    if (!this.isCurrent(scope, generation)) return;

    const currentDetails = details?.shopId === scope.shopId ? details : null;
    this.details.set(currentDetails);
    this.refreshing.set(false);
    const tax = currentDetails?.taxProfile;
    this.isRegularShop.set(tax?.taxRegime === 'Regular');
    this.minHsnDigits.set(tax?.taxRegime === 'Regular' ? minimumHsnDigits(undefined, tax.eInvoiceStatus) : 4);
    if (tax?.taxRegime !== 'Regular' || !canReadFilingProfile) return;

    const profile = await firstValueFrom(
      this.http.get<GstFilingProfileDto>(SHOP_ENDPOINTS.gstFilingProfile(scope.shopId), options).pipe(
        catchError(() => of(null)),
        takeUntilDestroyed(this.destroyRef),
      ),
      { defaultValue: null },
    );
    if (this.isCurrent(scope, generation)) {
      this.minHsnDigits.set(minimumHsnDigits(profile?.inForceToday?.turnoverBand, tax.eInvoiceStatus));
    }
  }

  private isCurrent(scope: ShopScope, generation: number): boolean {
    return this.activeScope() === scope && this.online() && this.generation === generation;
  }
}
