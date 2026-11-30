import { InjectionToken } from '@angular/core';
import { connectAdminLive } from './admin-live';

export const ADMIN_LIVE_TRANSPORT = new InjectionToken('Provider live connection', {
  providedIn: 'root',
  factory: () => connectAdminLive,
});
