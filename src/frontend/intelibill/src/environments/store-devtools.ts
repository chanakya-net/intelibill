import { isDevMode } from '@angular/core';
import { provideStoreDevtools } from '@ngrx/store-devtools';

export const storeDevtools = [provideStoreDevtools({ maxAge: 25, logOnly: !isDevMode() })];
