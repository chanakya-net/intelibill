import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Actions } from '@ngrx/effects';
import { Subject } from 'rxjs';
import { beforeEach, describe, expect, it } from 'vitest';

import { SHOP_ENDPOINTS } from '../../core/auth/auth.constants';
import { AuthService } from '../../core/auth/auth.service';
import { ShopContextService } from '../../core/context/shop-context.service';
import { ShopUpdatesSignalRService } from '../../core/services/shop-updates-signalr.service';
import { ShopsActions } from '../../features/shops/state/shops.actions';
import type { ShopDetails } from '../../features/shops/services/shop.service';
import { ShopGstCatalogueContextService } from './shop-gst-catalogue-context.service';

describe('ShopGstCatalogueContextService', () => {
  const scope = signal({ userId: 'user', shopId: 'a', epoch: 1 });
  const session = signal({ activeShopId: 'a' });
  let events: Subject<object>;
  let reconnect: Subject<void>;
  let http: HttpTestingController;
  let service: ShopGstCatalogueContextService;

  function details(shopId: string, canUseGstReturns?: boolean): ShopDetails {
    return { shopId, canUseGstReturns, taxProfile: { taxRegime: 'Regular' } } as ShopDetails;
  }

  function start(): void {
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { session } },
      { provide: ShopContextService, useValue: { scope, dataRestricted: () => false } },
      { provide: Actions, useFactory: () => new Actions(events) },
      { provide: ShopUpdatesSignalRService, useValue: { reconnected$: reconnect } },
    ] });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(ShopGstCatalogueContextService);
    TestBed.tick();
  }

  beforeEach(() => {
    scope.set({ userId: 'user', shopId: 'a', epoch: 1 });
    session.set({ activeShopId: 'a' });
    events = new Subject();
    reconnect = new Subject();
    start();
  });

  it('resolves independently of filing profile and retries old responses', async () => {
    expect(service.capability().status).toBe('loading');
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a'));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null, { status: 500, statusText: 'Error' });
    await Promise.resolve();
    expect(service.capability().status).toBe('error');
    service.refresh();
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null, { status: 500, statusText: 'Error' });
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: true });
  });

  it('retries a failed shop read after reconnecting', async () => {
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(null, { status: 500, statusText: 'Error' });
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    await Promise.resolve();
    expect(service.capability().status).toBe('error');
    reconnect.next();
    expect(service.capability().status).toBe('loading');
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', false));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
  });

  it('only exposes the sales mode from the current resolved shop', async () => {
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush({ ...details('a', false), salesGstMode: 'NoGst' });
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    await Promise.resolve();
    expect(service.salesGstMode()).toBe('NoGst');

    scope.set({ userId: 'user', shopId: 'b', epoch: 2 });
    session.set({ activeShopId: 'b' });
    expect(service.salesGstMode()).toBeUndefined();
    TestBed.tick();
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush(null, { status: 500, statusText: 'Error' });
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('b')).flush(null);
    await Promise.resolve();
    expect(service.salesGstMode()).toBeUndefined();

    reconnect.next();
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush({ ...details('b', false), salesGstMode: 'Composition' });
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('b')).flush(null);
    await Promise.resolve();
    expect(service.salesGstMode()).toBe('Composition');
  });

  it('drops a read started before a same-shop save', async () => {
    const old = http.expectOne(SHOP_ENDPOINTS.details('a'));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    events.next(ShopsActions.updateShopTaxProfileSucceeded({ details: details('a', true) }));
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    await Promise.resolve();
    old.flush(details('a', false));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: true });
  });

  it('never exposes the previous shop after a switch', async () => {
    const old = http.expectOne(SHOP_ENDPOINTS.details('a'));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush(null);
    scope.set({ userId: 'user', shopId: 'b', epoch: 2 });
    session.set({ activeShopId: 'b' });
    expect(service.capability().status).toBe('loading');
    TestBed.tick();
    old.flush(details('a', true));
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush(details('b', false));
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('b')).flush(null);
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
  });
});
