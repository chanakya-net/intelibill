import { inject } from '@angular/core';
import { CanActivateFn, Router, Routes } from '@angular/router';

import { ShopPermissionsService } from '../../core/layout/shop-permissions.service';

export const gstReturnsGuard: CanActivateFn = () => {
  const permissions = inject(ShopPermissionsService);
  const router = inject(Router);
  if (permissions.isOwnerOrManagerOfActiveShop()) {
    return true;
  }
  return router.createUrlTree(['/dashboard']);
};

export const gstReturnsRoutes: Routes = [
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
