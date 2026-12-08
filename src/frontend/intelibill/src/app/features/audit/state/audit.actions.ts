import type { ListAuditEventsResponse } from '@intelibill/api';
import { createActionGroup, emptyProps, props } from '@ngrx/store';

import type { ShopScope } from '../../../core/context/shop-scope';
import type { AuditActorOption, AuditFilters } from './audit.models';

export const AuditActions = createActionGroup({
  source: 'Audit',
  events: {
    'Load Events': props<{
      readonly requestId: string;
      readonly scope: ShopScope;
      readonly filters: AuditFilters;
      readonly cursor?: string | null;
      readonly append: boolean;
    }>(),
    'Load Events Succeeded': props<{
      readonly requestId: string;
      readonly response: ListAuditEventsResponse;
      readonly append: boolean;
    }>(),
    'Load Events Failed': props<{
      readonly requestId: string;
      readonly errorKey: string;
      readonly windowExceeded: boolean;
      readonly append: boolean;
    }>(),
    'Load Actors': props<{
      readonly requestId: string;
      readonly scope: ShopScope;
    }>(),
    'Load Actors Succeeded': props<{
      readonly requestId: string;
      readonly actors: readonly AuditActorOption[];
    }>(),
    'Load Actors Failed': props<{
      readonly requestId: string;
    }>(),
    'Select Event': props<{ readonly eventId: string | null }>(),
    'Clear Error': emptyProps(),
  },
});
