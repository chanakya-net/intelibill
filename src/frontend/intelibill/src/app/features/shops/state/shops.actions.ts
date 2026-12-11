import { createActionGroup, emptyProps, props } from '@ngrx/store';

import type { UserShop } from '../../../core/auth/auth.models';
import type {
  CreateShopRequest,
  ShopDetails,
  UpdateBankDetailsRequest,
  UpdateShopRequest,
  UpdateShopTaxProfileRequest,
} from '../services/shop.service';

export type ShopMutationType =
  | 'create'
  | 'update'
  | 'update-bank-details'
  | 'update-tax-profile'
  | 'set-default'
  | 'switch';

export const ShopsActions = createActionGroup({
  source: 'Shops',
  events: {
    'Load Shops Requested': emptyProps(),
    'Load Shops Succeeded': props<{ shops: readonly UserShop[] }>(),
    'Load Shops Failed': props<{ errorMessage: string }>(),

    'Select Shop': props<{ shopId: string }>(),

    'Load Shop Details Requested': props<{ shopId: string }>(),
    'Load Shop Details Succeeded': props<{ details: ShopDetails }>(),
    'Load Shop Details Failed': props<{
      errorMessage: string;
      shopId?: string;
      licenceRefused?: boolean;
      securitySuspended?: boolean;
    }>(),

    'Create Shop Requested': props<{ payload: CreateShopRequest }>(),
    'Create Shop Succeeded': emptyProps(),
    'Create Shop Failed': props<{ errorMessage: string }>(),

    'Update Shop Requested': props<{ shopId: string; payload: UpdateShopRequest }>(),
    'Update Shop Succeeded': props<{ details: ShopDetails }>(),
    'Update Shop Failed': props<{
      errorMessage: string;
      shopId?: string;
      licenceRefused?: boolean;
      securitySuspended?: boolean;
    }>(),

    // Moves this device into another shop. 'Set Default Shop' below stores a preference and moves
    // no device, which is why the two are separate events.
    'Switch Active Shop Requested': props<{ shopId: string }>(),
    'Switch Active Shop Succeeded': props<{ shopId: string }>(),
    'Switch Active Shop Failed': props<{ errorMessage: string }>(),

    'Set Default Shop Requested': props<{ shopId: string }>(),
    'Set Default Shop Succeeded': emptyProps(),
    'Set Default Shop Failed': props<{ errorMessage: string }>(),

    'Update Shop Bank Details Requested': props<{ shopId: string; payload: UpdateBankDetailsRequest }>(),
    'Update Shop Bank Details Succeeded': props<{ details: ShopDetails }>(),
    'Update Shop Bank Details Failed': props<{
      errorMessage: string;
      shopId?: string;
      licenceRefused?: boolean;
      securitySuspended?: boolean;
    }>(),

    'Update Shop Tax Profile Requested': props<{ shopId: string; payload: UpdateShopTaxProfileRequest }>(),
    'Update Shop Tax Profile Succeeded': props<{ details: ShopDetails }>(),
    'Update Shop Tax Profile Failed': props<{
      errorMessage: string;
      shopId?: string;
      licenceRefused?: boolean;
      securitySuspended?: boolean;
    }>(),

    // A settings form that saves on its own learned that this shop's access has changed.
    'Shop Licence Refused': props<{ shopId: string; securitySuspended: boolean; errorMessage: string }>(),

    'Clear Error': emptyProps(),
    'Clear Mutation Status': emptyProps(),
  },
});
