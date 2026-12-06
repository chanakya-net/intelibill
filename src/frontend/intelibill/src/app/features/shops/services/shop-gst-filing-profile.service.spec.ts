import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { SHOP_ENDPOINTS } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { ScopeMismatchError } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { GstFilingProfileDto } from './shop-gst-filing-profile.models';
import { ShopGstFilingProfileService } from './shop-gst-filing-profile.service';

const SAMPLE_PROFILE: GstFilingProfileDto = {
  shopId: 'shop-1',
  registrationDate: '2024-04-01',
  latestRevision: 1,
  inForceToday: {
    revision: 1,
    effectiveFrom: '2026-04-01',
    filingFrequency: 'Quarterly',
    turnoverBand: 'UpToFiveCrore',
    declaredBy: 'Asha Rao',
    declaredAt: '2026-04-01T05:00:00Z',
    reason: 'Opted into QRMP',
  },
  revisions: [
    {
      revision: 1,
      effectiveFrom: '2026-04-01',
      filingFrequency: 'Quarterly',
      turnoverBand: 'UpToFiveCrore',
      declaredBy: 'Asha Rao',
      declaredAt: '2026-04-01T05:00:00Z',
      reason: 'Opted into QRMP',
    },
  ],
};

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
    service: TestBed.inject(ShopGstFilingProfileService),
    http: TestBed.inject(HttpTestingController),
    release,
  };
}

describe('ShopGstFilingProfileService', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
  });

  it('requests GET on the shop gst-filing-profile endpoint', async () => {
    const { service, http } = setup('Manager');

    const promise = firstValueFrom(service.get('shop-1'));
    const req = http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('shop-1'));
    expect(req.request.method).toBe('GET');
    req.flush(SAMPLE_PROFILE);

    await expect(promise).resolves.toEqual(SAMPLE_PROFILE);
  });

  it('sends PUT declaration payload for owner and releases the shop mutation lease', async () => {
    const { service, http, release } = setup('Owner');
    const payload = {
      effectiveFrom: '2026-07-01',
      filingFrequency: 'Monthly' as const,
      turnoverBand: 'UpToFiveCrore' as const,
      registrationDate: '2024-04-01',
      expectedRevision: 1,
      reason: 'Switch to monthly',
    };

    const promise = firstValueFrom(service.declare('shop-1', payload));
    const req = http.expectOne(SHOP_ENDPOINTS.gstFilingProfile('shop-1'));
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(payload);
    req.flush(SAMPLE_PROFILE);

    await expect(promise).resolves.toEqual(SAMPLE_PROFILE);
    expect(release).toHaveBeenCalledTimes(1);
  });

  it('rejects PUT when role is not owner', async () => {
    const { service } = setup('Manager');

    await expect(
      firstValueFrom(
        service.declare('shop-1', {
          effectiveFrom: '2026-07-01',
          filingFrequency: 'Monthly',
          turnoverBand: 'UpToFiveCrore',
          registrationDate: null,
          expectedRevision: 0,
          reason: 'Blocked',
        }),
      ),
    ).rejects.toBeInstanceOf(ScopeMismatchError);
  });
});
