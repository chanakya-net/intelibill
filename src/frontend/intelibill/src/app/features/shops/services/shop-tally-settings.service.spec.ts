import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';

import { SHOP_ENDPOINTS } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { ScopeMismatchError } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopTallySettingsService } from './shop-tally-settings.service';

function setup(role: 'Owner' | 'Manager' = 'Owner') {
  const release = vi.fn();
  const session = signal({
    user: { id: 'user-1' },
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', role }],
  });
  const scope = signal({ userId: 'user-1', shopId: 'shop-1', epoch: 1 });

  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: AuthService, useValue: { session } },
      {
        provide: ShopContextService,
        useValue: {
          scope,
          beginMutation: vi.fn(() => ({ release })),
        },
      },
    ],
  });

  return {
    service: TestBed.inject(ShopTallySettingsService),
    http: TestBed.inject(HttpTestingController),
    release,
  };
}

describe('ShopTallySettingsService', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
  });

  it('requests GET on the shop tally-settings endpoint', async () => {
    const { service, http } = setup('Manager');

    const promise = firstValueFrom(service.get('shop-1'));
    const req = http.expectOne(SHOP_ENDPOINTS.tallySettings('shop-1'));
    expect(req.request.method).toBe('GET');
    req.flush({ shopId: 'shop-1', companyName: 'Green Mart', version: 2 });

    await expect(promise).resolves.toEqual({
      shopId: 'shop-1',
      companyName: 'Green Mart',
      version: 2,
    });
  });

  it('sends PUT body for owner and releases the shop mutation lease', async () => {
    const { service, http, release } = setup('Owner');

    const promise = firstValueFrom(
      service.update('shop-1', { companyName: 'Intelibill QA', expectedVersion: 1 }),
    );
    const req = http.expectOne(SHOP_ENDPOINTS.tallySettings('shop-1'));
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ companyName: 'Intelibill QA', expectedVersion: 1 });
    req.flush({ shopId: 'shop-1', companyName: 'Intelibill QA', version: 2 });

    await expect(promise).resolves.toEqual({
      shopId: 'shop-1',
      companyName: 'Intelibill QA',
      version: 2,
    });
    expect(release).toHaveBeenCalledTimes(1);
  });

  it('rejects PUT when role is not owner', async () => {
    const { service } = setup('Manager');

    await expect(
      firstValueFrom(service.update('shop-1', { companyName: 'Blocked', expectedVersion: 0 })),
    ).rejects.toBeInstanceOf(ScopeMismatchError);
  });
});
