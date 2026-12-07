import { inject } from '@angular/core';
import { Router, type Routes } from '@angular/router';
import { ShopPermissionsService } from '../../core/layout/shop-permissions.service';

export const supplierBillRoutes: Routes = [
  {
    path: '',
    canActivate: [() => inject(ShopPermissionsService).isOwnerOrManagerOfActiveShop() || inject(Router).parseUrl('/dashboard')],
    children: [
      { path: '', pathMatch: 'full', loadComponent: () =>
        import('./pages/supplier-bills-page.component').then((m) => m.SupplierBillsPageComponent) },
      { path: 'new', loadComponent: () =>
        import('./pages/supplier-bill-entry-page.component').then((m) => m.SupplierBillEntryPageComponent) },
      { path: ':billId', loadComponent: () =>
        import('./pages/supplier-bill-detail-page.component').then((m) => m.SupplierBillDetailPageComponent) },
    ],
  },
];
