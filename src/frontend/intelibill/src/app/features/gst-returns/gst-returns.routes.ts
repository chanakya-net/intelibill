import { inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { filter, map, take } from 'rxjs';
import { ShopGstCatalogueContextService } from '../../shared/gst/shop-gst-catalogue-context.service';
import { provideEffects } from '@ngrx/effects';
import { provideState } from '@ngrx/store';
import { type CanActivateFn, type Routes, Router } from '@angular/router';

import { Gstr3bFacade } from './gstr3b/gstr3b.facade';
import { gstr3bFeature } from './gstr3b/gstr3b.state';
import { Gstr2bEffects } from './gstr2b/gstr2b.effects';
import { Gstr2bFacade } from './gstr2b/gstr2b.facade';
import { gstr2bFeature } from './gstr2b/gstr2b.state';
import { ShopPermissionsService } from '../../core/layout/shop-permissions.service';

export const gstReturnsGuard: CanActivateFn = () => {
  const permissions = inject(ShopPermissionsService);
  const router = inject(Router);
  if (!permissions.isOwnerOrManagerOfActiveShop()) {
    return router.createUrlTree(['/dashboard']);
  }
  const capability = inject(ShopGstCatalogueContextService).capability;
  return toObservable(capability).pipe(
    filter((state) => state.status !== 'loading'),
    take(1),
    map((state) => state.status === 'ready' && state.allowed && permissions.isOwnerOrManagerOfActiveShop()
      ? true : router.createUrlTree(['/dashboard'])),
  );
};

export const gstReturnsRoutes: Routes = [
  {
    path: 'gstr3b',
    canActivate: [gstReturnsGuard],
    providers: [provideState(gstr3bFeature), Gstr3bFacade],
    loadComponent: () => import('./gstr3b/gstr3b-page.component').then((m) => m.Gstr3bPageComponent),
  },
  {
    path: 'gstr2b',
    canActivate: [gstReturnsGuard],
    providers: [provideState(gstr2bFeature), provideEffects(Gstr2bEffects), Gstr2bFacade],
    loadComponent: () => import('./gstr2b/gstr2b-page.component').then((m) => m.Gstr2bPageComponent),
  },
  {
    path: '',
    canActivate: [gstReturnsGuard],
    loadComponent: () =>
      import('./pages/gst-returns-overview-page/gst-returns-overview-page.component').then(
        (m) => m.GstReturnsOverviewPageComponent,
      ),
  },
  {
    path: 'gstr1',
    canActivate: [gstReturnsGuard],
    loadComponent: () =>
      import('./pages/gstr1-page/gstr1-page.component').then((m) => m.Gstr1PageComponent),
  },
];
