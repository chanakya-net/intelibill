import { inject } from '@angular/core';
import { type CanActivateFn, Router } from '@angular/router';

import { ShopPermissionsService } from '../layout/shop-permissions.service';

export const auditGuard: CanActivateFn = () => {
  const permissions = inject(ShopPermissionsService);
  const router = inject(Router);

  if (permissions.isOwnerOfActiveShop()) {
    return true;
  }

  return router.createUrlTree(['/dashboard']);
};
