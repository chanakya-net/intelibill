import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { firstValueFrom, isObservable } from 'rxjs';
import { describe, expect, it } from 'vitest';

import { ShopPermissionsService } from '../../core/layout/shop-permissions.service';
import { ShopGstCatalogueContextService, type GstReturnsCapability } from '../../shared/gst/shop-gst-catalogue-context.service';
import { gstReturnsGuard, gstReturnsRoutes } from './gst-returns.routes';

describe('GST Returns guard', () => {
  function setup(allowedRole: boolean, initial: GstReturnsCapability) {
    const capability = signal(initial);
    const role = signal(allowedRole);
    const fallback = { fallback: true };
    TestBed.configureTestingModule({ providers: [
      { provide: ShopPermissionsService, useValue: { isOwnerOrManagerOfActiveShop: role } },
      { provide: ShopGstCatalogueContextService, useValue: { capability } },
      { provide: Router, useValue: { createUrlTree: () => fallback } },
    ] });
    return { capability, role, fallback, run: () => TestBed.runInInjectionContext(() => gstReturnsGuard(null as never, null as never)) };
  }

  it('guards every GST report route', () => {
    expect(gstReturnsRoutes.map((route) => route.path)).toEqual(['gstr3b', 'gstr2b', '', 'gstr1']);
    for (const route of gstReturnsRoutes) expect(route.canActivate).toContain(gstReturnsGuard);
  });

  it('waits for the current capability and permits an eligible manager', async () => {
    const { capability, run } = setup(true, { status: 'loading' });
    const result = run();
    if (!isObservable(result))
      throw new Error('Expected an asynchronous guard');
    const decision = firstValueFrom(result);
    TestBed.tick();
    capability.set({ status: 'ready', allowed: true });
    TestBed.tick();
    await expect(decision).resolves.toBe(true);
  });

  it.each<GstReturnsCapability>(
    [{ status: 'ready', allowed: false }, { status: 'error' }]
  )('redirects an unavailable or ineligible shop', async (initial) => {
      const { run, fallback } = setup(true, initial);
      const result = run();
      if (!isObservable(result))
        throw new Error('Expected an asynchronous guard');
      const decision = firstValueFrom(result);
      TestBed.tick();
      await expect(decision).resolves.toBe(fallback);
    });

  it('rechecks role after a pending shop read', async () => {
    const { capability, role, fallback, run } = setup(true, { status: 'loading' });
    const result = run();
    if (!isObservable(result))
      throw new Error('Expected an asynchronous guard');
    const decision = firstValueFrom(result);
    TestBed.tick();
    role.set(false);
    capability.set({ status: 'ready', allowed: true });
    TestBed.tick();
    await expect(decision).resolves.toBe(fallback);
  });

  it('denies staff even when the registration is eligible', () => {
    const { run, fallback } = setup(false, { status: 'ready', allowed: true });
    expect(run()).toBe(fallback);
  });
});
