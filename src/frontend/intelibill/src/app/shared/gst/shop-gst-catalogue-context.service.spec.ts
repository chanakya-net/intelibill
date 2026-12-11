import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Actions } from '@ngrx/effects';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { SHOP_ENDPOINTS } from '../../core/auth/auth.constants';
import { AuthService } from '../../core/auth/auth.service';
import { ShopContextService } from '../../core/context/shop-context.service';
import { ShopUpdatesSignalRService } from '../../core/services/shop-updates-signalr.service';
import { ShopsActions } from '../../features/shops/state/shops.actions';
import type { ShopDetails } from '../../features/shops/services/shop.service';
import { ShopGstCatalogueContextService } from './shop-gst-catalogue-context.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShopGstCatalogueContextService', () => {
  const scope = signal({ userId: 'user', shopId: 'a', epoch: 1 });
  const session = signal({ activeShopId: 'a', shops: [{ shopId: 'a', role: 'Staff' }] });
  const restricted = signal(false);
  const updates = new Subject<{ eventType: string; shopId: string }>();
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
      { provide: ShopContextService, useValue: { scope, dataRestricted: restricted } },
      { provide: Actions, useFactory: () => new Actions(events) },
      { provide: ShopUpdatesSignalRService, useValue: { reconnected$: reconnect, updates$: updates, startConnection: vi.fn() } },
    ] });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(ShopGstCatalogueContextService);
    TestBed.tick();
  }

  beforeEach(() => {
    scope.set({ userId: 'user', shopId: 'a', epoch: 1 });
    session.set({ activeShopId: 'a', shops: [{ shopId: 'a', role: 'Staff' }] });
    restricted.set(false);
    events = new Subject();
    reconnect = new Subject();
  });

  afterEach(() => vi.restoreAllMocks());

  it('denies old responses and lets staff retry without reading the filing profile', async () => {
    start();
    expect(service.capability().status).toBe('loading');
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a'));
    await Promise.resolve();
    expect(service.capability().status).toBe('error');
    service.refresh();
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: true });
    http.expectNone(SHOP_ENDPOINTS.gstFilingProfile('a'));
  });

  it('retries a failed shop read after reconnecting', async () => {
    start();
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(null, { status: 403, statusText: 'Forbidden' });
    await Promise.resolve();
    expect(service.capability().status).toBe('error');
    reconnect.next();
    expect(service.capability().status).toBe('loading');
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', false));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
  });

  it('only exposes the sales mode from the current resolved shop', async () => {
    start();
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush({ ...details('a', false), salesGstMode: 'NoGst' });
    await Promise.resolve();
    expect(service.salesGstMode()).toBe('NoGst');

    scope.set({ userId: 'user', shopId: 'b', epoch: 2 });
    session.set({ activeShopId: 'b', shops: [] });
    expect(service.salesGstMode()).toBeUndefined();
    TestBed.tick();
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush(null, { status: 403, statusText: 'Forbidden' });
    await Promise.resolve();
    expect(service.salesGstMode()).toBeUndefined();

    reconnect.next();
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush({ ...details('b', false), salesGstMode: 'Composition' });
    await Promise.resolve();
    expect(service.salesGstMode()).toBe('Composition');
  });

  it('drops a read started before a same-shop save', async () => {
    start();
    const old = http.expectOne(SHOP_ENDPOINTS.details('a'));
    events.next(ShopsActions.updateShopTaxProfileSucceeded({ details: details('a', true) }));
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
    await Promise.resolve();
    old.flush(details('a', false));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: true });
  });

  it('never exposes the previous shop after a switch', async () => {
    start();
    const old = http.expectOne(SHOP_ENDPOINTS.details('a'));
    scope.set({ userId: 'user', shopId: 'b', epoch: 2 });
    session.set({ activeShopId: 'b', shops: [] });
    expect(service.capability().status).toBe('loading');
    TestBed.tick();
    old.flush(details('a', true));
    http.expectOne(SHOP_ENDPOINTS.details('b')).flush(details('b', false));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
  });

  it('reads the filing profile only for a regular shop with an owner or manager', async () => {
    session.set({ activeShopId: 'a', shops: [{ shopId: 'a', role: 'Manager' }] });
    start();
    http.expectNone(SHOP_ENDPOINTS.gstFilingProfile('a'));
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: true });
    http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('a')).flush({ inForceToday: { turnoverBand: 'AboveFiveCrore' } });
    await Promise.resolve();
    expect(service.minHsnDigits()).toBe(6);

    updates.next({ eventType: 'ShopTaxProfileChanged', shopId: 'a' });
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush({
      ...details('a', false), taxProfile: { taxRegime: 'Unregistered' }, salesGstMode: 'NoGst',
    });
    await Promise.resolve();
    expect(service.noGst()).toBe(true);
    http.expectNone(SHOP_ENDPOINTS.gstFilingProfile('a'));
  });

  it('settles a pending capability when the shop becomes restricted or unselected', async () => {
    start();
    const request = http.expectOne(SHOP_ENDPOINTS.details('a'));
    restricted.set(true);
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
    request.flush(details('a', true));
    await Promise.resolve();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
    session.set({ activeShopId: '', shops: [{ shopId: 'a', role: 'Owner' }] });
    restricted.set(false);
    TestBed.tick();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
    http.expectNone(SHOP_ENDPOINTS.details('a'));
  });

  it('recovers after an offline boot without a SignalR event', async () => {
    vi.spyOn(window.navigator, 'onLine', 'get').mockReturnValue(false);
    start();
    expect(service.capability()).toEqual({ status: 'ready', allowed: false });
    http.expectNone(SHOP_ENDPOINTS.details('a'));
    window.dispatchEvent(new Event('online'));
    TestBed.tick();
    http.expectOne(SHOP_ENDPOINTS.details('a')).flush({ ...details('a', false), salesGstMode: 'NoGst' });
    await Promise.resolve();
    expect(service.salesGstMode()).toBe('NoGst');
  });

  it('retries a transient server failure without waiting for a reconnect', async () => {
    vi.useFakeTimers();
    try {
      start();
      http.expectOne(SHOP_ENDPOINTS.details('a')).flush(null, { status: 503, statusText: 'Unavailable' });
      await vi.advanceTimersByTimeAsync(500);
      http.expectOne(SHOP_ENDPOINTS.details('a')).flush(details('a', true));
      await Promise.resolve();
      expect(service.capability()).toEqual({ status: 'ready', allowed: true });
    } finally {
      vi.useRealTimers();
    }
  });
});
