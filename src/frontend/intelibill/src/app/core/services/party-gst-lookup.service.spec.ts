import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';

import { API_BASE_URL } from '../auth/auth.constants';
import { REQUEST_SCOPE, ScopeMismatchError } from '../context/scoped-request';
import { ShopContextService } from '../context/shop-context.service';
import type { ShopScope } from '../context/shop-scope';
import { PartyGstLookupService } from './party-gst-lookup.service';

describe('PartyGstLookupService', () => {
  function setup(owner: ShopScope | null = { userId: 'user-1', shopId: 'shop-1', epoch: 0 }) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ShopContextService, useValue: { scope: signal(owner) } },
      ],
    });
    return {
      service: TestBed.inject(PartyGstLookupService),
      http: TestBed.inject(HttpTestingController),
    };
  }

  it('requests registration for the selected role and shop and accepts pending replies', async () => {
    const { service, http } = setup();
    const gstin = '29ABCDE1234F1ZW';
    const pending = firstValueFrom(service.lookupRegistration(gstin, 'customer'));
    const request = http.expectOne(`${API_BASE_URL}/parties/gst-lookup`);

    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ gstin, partyType: 'customer' });
    expect(request.request.context.get(REQUEST_SCOPE)).toEqual({ userId: 'user-1', shopId: 'shop-1' });
    request.flush({ retryAfterSeconds: 3 }, { status: 202, statusText: 'Accepted' });
    await expect(pending).resolves.toEqual({ retryAfterSeconds: 3 });
    http.verify();
  });

  it('refuses to look up a party without a shop scope', async () => {
    const { service, http } = setup(null);

    await expect(firstValueFrom(service.lookupRegistration('29ABCDE1234F1ZW', 'supplier')))
      .rejects.toBeInstanceOf(ScopeMismatchError);
    http.verify();
  });
});
