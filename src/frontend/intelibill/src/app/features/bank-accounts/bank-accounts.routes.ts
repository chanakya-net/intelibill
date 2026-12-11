import type { Routes } from '@angular/router';
import { BankAccountsPageComponent } from './pages/bank-accounts-page.component';

export const bankAccountsRoutes: Routes = [
  {
    path: '',
    component: BankAccountsPageComponent,
  },
];
