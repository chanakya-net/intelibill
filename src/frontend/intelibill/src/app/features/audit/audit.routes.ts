import type { Routes } from '@angular/router';
import { provideEffects } from '@ngrx/effects';
import { provideState } from '@ngrx/store';

import { AuditEffects } from './state/audit.effects';
import { AuditFacade } from './state/audit.facade';
import { auditFeature } from './state/audit.reducer';

export const auditRoutes: Routes = [
  {
    path: '',
    providers: [provideState(auditFeature), provideEffects(AuditEffects), AuditFacade],
    loadComponent: () =>
      import('./pages/audit-page.component').then((m) => m.AuditPageComponent),
  },
];
