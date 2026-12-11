import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { Router, UrlTree } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';

import { ShopPermissionsService } from '../layout/shop-permissions.service';
import { auditGuard } from './audit.guard';

describe('auditGuard', () => {
  const isOwner = signal(false);

  beforeEach(() => {
    isOwner.set(false);
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        {
          provide: ShopPermissionsService,
          useValue: { isOwnerOfActiveShop: isOwner },
        },
      ],
    });
  });

  function runGuard() {
    return TestBed.runInInjectionContext(() =>
      auditGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
  }

  it('allows owners of the active shop', () => {
    isOwner.set(true);
    expect(runGuard()).toBe(true);
  });

  it('redirects non-owners to the dashboard', () => {
    isOwner.set(false);
    const result = runGuard();
    const router = TestBed.inject(Router);
    expect(result).toBeInstanceOf(UrlTree);
    expect(router.serializeUrl(result as UrlTree)).toBe('/dashboard');
  });
});
